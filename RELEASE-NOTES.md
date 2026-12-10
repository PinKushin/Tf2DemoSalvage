# Tf2DemoSalvage 0.1.0-beta.72

## Changes in 0.1.0-beta.72

One part of this release was compared with TF2: the crit glow (B903), by TF2 frames and the viewer's at the same ticks on specimens recorded for it, and its sound loop by TF2's sound log, not by ear. Nothing else was verified by looking against a TF2 frame, and no sound was listened to. Each other change follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all twelve test assemblies at or above their floors with no failures, then the UI suite with none failed on its final run (see *What has been verified*). Most of this release is how playback is built and seeks, and how your config and the command line are read.

- **Playback starts to be TF2's demo player, and a jump forward no longer freezes the window (D283, D284, B930, B931).** The viewer now has a player that reads the demo from the front, packet by packet, and steps what it shows one frame at a time, as TF2's demo player does; before, every question was answered from a whole-demo timeline. Doors are the first class drawn this way, and every other class is still answered by the timeline until the next step of D283 moves it over. A jump past the part already played, such as the End button, used to replay the whole demo on the window's thread, which took 35.2 s on `z1800` and left the window not answering. A second background walk now snapshots the demo ahead of playback, and a far jump lands from the walk's latest snapshot before the target. Until the walk has reached the target, the jump waits and the doors stay as the timeline draws them; each frame asks again, and the jump lands once the walk is there. How long that wait lasts on a full match, and how much memory the walk holds, have not been measured (see *Known gaps*). A frame played at any speed now runs as one frame however long it is, as TF2's `Host_FilterTime` runs it; before, a played frame more than a quarter second long was replayed like a jump. The walk and the wait are above Valve (D284, `docs/ABOVE-VALVE.md`).

- **A jump to the end no longer stalls on its sounds, or on classifying the whole demo (B932, B934).** The first jump far ahead used to classify every track's listings on the window's thread, which took 3 to 7 s on `z1800`; a load now does that on a thread of its own. A jump that skips ahead used to start every static sound in the ticks it skipped, converting each one's whole wave before the 64-channel cap refused it. It now checks the channel first, as TF2's `S_StartStaticSound` does, and the slow sound on the `z1800` end jump fell from 2,726 to 409 ms (docs/measurements/2026-12-09-b934-static-sound-skip.md). Some starts are still refused for want of an audio source (B935, in *Known gaps*), and nobody has listened to the end jump.

- **A seek lands on the picture playing there shows (B876, D270, D271).** Seeking, scrubbing, rewinding or skipping forward to a tick now draws what playing to that tick draws, like scrubbing a video file. TF2's own seek reads 99 commands a frame and can land a few ticks off its playback, with walk cycles, feet and client-side animations out of step; the viewer no longer copies that. To do it, the state animations build up over time (walk and prop cycles, restart counts, feet, minigun barrels, footsteps, sound variants) is saved every 133 ticks by a background pass that starts after a demo loads, and a seek replays at most two seconds from the nearest save. The pass took 76 s on `z1800` and 172 s on `f12` here and holds 1.3 to 2 GB more memory until it ends (docs/measurements/2026-12-01-d271-light-step-and-pass.md, docs/measurements/2026-12-01-b876-pass-one-window.md). A seek to a part the pass has not reached is drawn at once, approximately (1.35 s on `z1800` at tick 30000), and redrawn exactly when the pass gets there. A rewind of 600 ticks took a median of 240 ms. Sounds that depend on what the camera saw or heard (the HUD's, bullet impacts, first-person weapon sounds) are rebuilt only from the two seconds before the target. While playing backwards the HUD is approximate (no kill feed, the spectator item panel not replayed) and exact again on the first frame after reverse play stops, about 0.5 ms a reverse frame against 28-56 ms exact (docs/measurements/2026-12-02-b876-fix17.md); the new setting `demo_reverse_hud_exact 1` keeps it exact on every frame (D276).

- **The background pass that makes a seek exact decodes the demo once (B920, B891).** The pass that saves the state a seek restores used to decode the demo a second time when the delay between frames rose after its first save; it now reads the demo's reach from its messages first and decodes once. On the granary specimen it took 48.1 s cold against 119.9 s, and 62.7 s warm against 89.6 s, with the reach unchanged. A trim of the saved histories also keeps what TF2's list still holds at the cut, which costs nothing measurable on `z1800` (a resume copies 173.6 MB on average either way). `z1800` and `f12` were not retimed, so the 76 s and 172 s above are from before this change.

- **A crit-boosted player's weapon glows, tints and hums (B902, B903, B906, B909).** TF2 draws branching lightning round a crit-boosted player's weapon, tints the model in the team's color, and loops `Weapon_General.CritPower`. The viewer never saw the condition (B902: the condition list's word was unread), so it drew none of it. It now draws the glow on every player's weapon and on the local player's view model, follows the engine's rules for when the glow restarts, fades or ends (a switch, a cloak, a disguise, a deleted weapon), and loops the sound. A demoman's shield charge, when it reaches its crit, now plays TF2's charge-crit sound on that edge and stops it with it (B906). The loop's first start used to land two ticks late while its sample loaded; the effect and sound paths are now warmed at level load, which fixes the late start for the first-use compile only: six runs reached the crit start, four on its tick (177) and two late for a cause not separated (B909). On specimens recorded for it, the glow's cool-down redness at ticks 132, 133 and 134 matched TF2's to 0.1 on a red-minus-green score over the same crop, and the loop's two starts fell the same 652 ticks apart. TF2's loop stop at tick 885 is inferred from the charge-off sound, not read. Nobody has listened to the loop or the charge sound.

- **Every particle system the demo's server precached now draws (B905).** A map load uploaded textures only for the particle systems the demo's messages named, so an effect the client makes on its own, with no message, drew nothing. The viewer now loads every name in the demo's `ParticleEffectNames` table, as TF2 precaches each entry as it arrives; on one specimen the list went from 12 systems to 6,054. The cost is 1.3 to 3.5 s more textures at load and about 680 MB more managed memory (docs/measurements/2026-12-05-b905-precache-every-particle-name.md). No capture of a `healthgained_*` effect was looked at.

- **A paused frame is frozen, and scrolling materials move (D279, B912 to B917, B914).** While you pause, nothing drawn moves now: jiggle bones, the HUD's clock, the bloom amount, a HUD model panel's jiggle bones and the water's scrolling hold, so two captures seconds apart are the same picture. This is above Valve, which keeps some of these running through a demo pause (D279, `docs/ABOVE-VALVE.md`); playback itself is unchanged. A related fault was fixed in the same branch: the material proxies' clock was never set in the viewer, so every `Sine`, `TextureScroll` and `AnimatedTexture` material, water's bump scroll included, drew at time 0 and stood still while a demo played. They now read the client's clock, and water's wall-clock scroll (`$scroll1`, `$scroll2`) runs on the wall clock as TF2's does (B914, B916).

- **A sound from one demo no longer plays at the start of the next (B907, B918).** Sounds emitted while no sound schedule or no audio device was present were kept and all played on the first frame that had one, and a demo's leftovers could play in the next demo. They are now dealt with or forgotten, as `S_StopAllSounds` does when a demo opens. A machine with no audio device still keeps a divergence, filed.

- **The viewer no longer crashes when the background pass and a frame build the same weapon skin (B919).** The paint-kit caches in `WeaponModels` were written from two threads at once, which crashed the viewer intermittently; they are now thread-safe.

- **A corpse's physics runs to the end of `z1800` (B911).** The corpse record of `z1800` died at tick 21102, so no death camera after it aimed at a corpse. A contact's merge now keeps the simulation unit its caller names, as the engine's does, and the record runs to tick 54305 (2,205 bodies), read from the viewer's own log. No death camera past tick 21102 was watched.

- **Loading `z1800`'s timeline takes about 18.7 s, not 32 to 42 s (perf/demo-load).** Two decode costs were cut with the output unchanged. Scans for pose parameters, bone controllers, overlay layers and angles now read only the keys they can match, which took the entities' decode from 15.4 to 19.6 s down to 5.8 s. A player's carried items are made again only when the item entity changed, which took the frames' decode from about 12 s to 7.5 s. Warm builds measured 31.67 to 41.96 s before and 18.52 to 18.92 s after, cold 42.6 s before and 23.8 to 24.6 s after, on a headless probe in Release; every frame, soundscape, prop and collection hashed identical to before on `z1800` and one SourceTV match. The viewer's own load log line was not taken.

- **Vision flags are applied on the playback side, so Pyrovision, Halloween and Romevision swap models as TF2 does (B873).** The local player's vision flags are now computed once per render from inputs the build records for each command, as `UpdateLocalPlayerVisionFlags` does, and the model index is validated at every draw. A pickup, ammo pack or wearable the server gave a Pyro, Halloween or Rome model now draws it from the first frame its flag is on, and a TF weapon's world model is translated by the flags of the render that read its update. A model a map packs in its own pakfile, and an item's model the wire does not name, now reach the build with their facts, and the decode waits for the map so the level's model facts are read first. Nothing here was looked at on a screen.

- **Animation and interpolation follow TF2's per-frame state more closely (B860, B870, B871, B878, B880).** Each of these is a small difference in the moments after a rise in the interpolation delay, a new entity, a model change or a sequence change, and none was compared with a TF2 frame. After the delay rises the viewer holds what TF2's lists hold and no longer re-blends (B860). Pose parameters interpolate as TF2's `_Interpolate` does, and a model change no longer seeds them from the end of the recording (B870). A created entity's histories start from TF2's three reset entries at its arrival (B871). A server-animated entity's cycle resets on an update whose sequence parity differs from its last bone setup, and a sequence change on an entity that was not drawn fades from its last drawn state, where the viewer faded from its last simulated one (B878, B880). The two clocks TF2 keeps, the run clock and `curtime`, are now kept as it keeps them, so a pause takes entities and viewmodels off the interpolation list until their next latch, and particles sleep on `curtime`. Open parts are in *Known gaps*.

- **The server's settings take effect at the moment they were set (B839, B843, B848, B849).** A demo's server can change replicated settings in the middle of a recording. The HUD and the game's events used to read the values at the end of the recording; they now read them as of their own tick, as TF2 reads them as each packet arrives. The free camera, the Halloween and Christmas checks and each shot's fixed spread read them at their own moment too, and the interpolation delay follows the server's ratio bounds tick by tick.

- **A spectator camera key is a key bound exactly to `+attack`, `+attack2` or `+jump` (B844).** In TF2, a key whose whole binding is exactly one of those (case-sensitive), on the press, runs `spec_next`, `spec_prev` or `spec_mode` and does nothing else; an exact `+strafe` turns the auto-director on. The viewer now does the same, and every other route to those buttons only sets the button (D266, the owner's decision). `spec_*` are commands an alias cannot shadow, and `spec_mode` with one argument does nothing here (B851).

- **A command that `wait` put off runs at its tick, a config's one-shots included (B840, B841).** The console is now one queue as TF2's `CCommandBuffer` is: a command due now is linked ahead of what waits, an alias body runs next from the loop instead of nesting on the stack, and a `wait` loop runs every tick for ever. A config's `wait; screenshot` or `wait; demo_togglepause` now acts at its tick. A screenshot while a demo plays needs `cl_playback_screenshots`, `firstperson` and `thirdperson` do nothing on a SourceTV recording, `thirdperson` needs cheats, and a buffered `+attack` or `+jump` only sets the button, all as in TF2. A reread of a config, or the launch line's replay, runs no one-shot a first read already ran.

- **The map search runs with no Steam folder known (B890).** Without a Steam folder, the map search answered nothing before it looked in the game folder's `maps` and in the viewer's own downloads, so a map `TF2_FOLDER` holds was downloaded and then not drawn. It now looks there first, as D203 says. Nothing drawn changes on a machine where the viewer finds Steam.

- **`bind` and `unbind` know TF2's key names (B826).** A key name TF2 does not know, such as `ESC` (TF2's is `ESCAPE`) or `NUMPAD3` (TF2's is `KP_PGDN`), now prints `"<name>" isn't a valid key` and binds nothing, as TF2 does; before, the viewer kept it. Names match TF2's table ignoring case, and the old joystick spelling `aux<n>` binds the button TF2 gives it. The keypad, the punctuation keys, Scroll Lock and the Application key now answer to TF2's names (`KP_PGDN`, `,`, `SCROLLLOCK`, `APP` …), so a TF2 config's binds on them work; a config that named them in the viewer's old Windows spelling (`NumPad3`, `Oemcomma`) needs TF2's names instead. The viewer's own chords, such as `CTRL+e`, can still be bound from a config: TF2 has no chords, so this is above Valve.

- **The launch line is one command buffer, as TF2's (B830).** TF2 adds every `+command` on the command line to its console in one go, and a command of 511 bytes or more is refused together with every `+command` after it; the ones before it still run. The viewer now does the same, where before it refused only the long command. A setting in the refused command or after it is not applied either, the viewer's own folder settings (`cl_game_folder`, `cl_screenshot_folder`) included. Statements on one `+command`'s value before a refused statement still run, as in TF2.

- **A one-shot on the command line runs, as in TF2 (B829).** `+screenshot`, `+togglefullscreen`, `+resetcamera` and the viewer's other one-shot commands on the command line now run once the window is up and before the named demo opens, as TF2 runs every `+command`, with or without a demo named; before, they did nothing. `+opendemo` is skipped on a `--shot` or `--measure` run, where its dialog would wait for nobody. The same commands in a config still do nothing at startup. The viewer's own command names, such as `+togglefullscreen`, are not TF2's, so running them is above Valve.

- **An unknown `-flag` takes its value with it, as in TF2 (B828).** TF2 skips the word after any `-flag` unless it starts with `+` or `-`, so `-threads 4 a.dem` now ignores `4` and opens `a.dem`, where before the viewer tried to open a demo named `4`. A `.dem`, or the path of an existing folder written in full or with a `\` or `/` in it, is never taken as a value, so `-novid a.dem` still opens `a.dem`, where TF2 would not play it: this is above Valve. The viewer's own switches that take no value (`--autoplay`, `--colours`, `--windows`, `--first-person`, `--third-person`) still keep the word after them, so `--autoplay demos` keeps `demos` as a path where `-novid demos` drops it (B837, above Valve).

- **`-h` is TF2's window height, not help (B836).** A pasted TF2 launch line such as `-w 1920 -h 1080 a.dem` now opens `a.dem`, where before it showed the help and tried to open a demo named `1080`. `--help`, `-?` and `/?` still show the help. The window size itself is not applied.

- **A held menu shortcut fires once (B827).** Holding a menu shortcut such as `CTRL+w` (wireframe) repeated the menu action at the keyboard's repeat rate, so the view flickered and landed on whichever state the release caught. The press runs it once, as TF2 runs a bind on the press; the repeats do nothing.

- **An alias whose command is too long says so, as in TF2 (B835).** When an alias's body holds a command of 511 bytes or more, running it, from a key, a config line or the command line, now prints `Cbuf_AddText: buffer overflow` after the `Command too long` warning, as TF2 does; before, only the warning was printed.

- **`wait` works, as in TF2 (B832).** A `wait` in a config line, a bind, an alias or the command line now puts the commands after it off by one console run, or by its number (`wait 3`), where before they all ran at once. The console runs at the top of every frame and once more for each tick a playing demo moves, as TF2 runs it. A demo whose server set `sv_allow_wait_command 0` turns `wait` off while it plays, as joining that server turns it off in TF2.

- **The console's buffer holds 8192 bytes, as TF2's (B834).** TF2 queues every command of a line before running any of them, in a buffer of 8192 bytes, so a command line or an alias that does not fit beside what is already waiting is refused with every command after it, and prints `Cbuf_AddText: buffer overflow`. The viewer now does the same; before, it had no such limit. The overflow line now also comes before the commands of the refused line run, as in TF2.

## Changes in 0.1.0-beta.71

None of these changes was verified by looking against a TF2 frame. Each follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all twelve test assemblies at or above their floors with no failures, then the UI suite with none failed on its final run (see *What has been verified*). Most of this release is how your config and the command line are read, which now follows TF2's own code.

- **Config text is read the way TF2 reads it (B820, B823).** A config line, a key's bind and an alias body now run through one dispatcher, in TF2's order. `exec` works from a config and reads `cfg/<name>` from the same places your configs come from, with TF2's refusals. A file's lines end at a control byte and are capped at 1023 bytes, and a NUL ends the file. One command's work is bounded (nesting depth, 256 execs, 4096 alias runs a line; none of these bounds is read from TF2). Config text is split into words by bytes, as TF2 does, so a word ends at any byte of 0x80 or more: `bind k café` is five words in TF2, and now here. A cvar set takes the rest of its line, trimmed as TF2 trims it, and a UTF-16 `settings.cfg` loads.
- **A cvar's number reads as TF2 reads it (B823).** Every number is read the way C's `atof` reads it, and an int is that number cut to a whole one. A word where a number is expected reads as 0, `0x10` reads as 16, and `name 1 2` sets the value `1 2`.
- **`bind`, `unbind` and `unbindall` follow TF2's rules (B823).** `bind` acts at exactly three arguments and shows the current bind at two. `unbind` acts at exactly two and empties the binding. `unbindall` keeps Escape and the console key. Escape always binds `cancelselect`, and `unbind` refuses it. A key bound to `toggle sv_cheats` now toggles it. A fresh viewer no longer logs cheat reverts that never happened. On the author's TF2 install the log now reports 12 of 79 binds applied (measured 2026-11-24).
- **A bare key can run any menu action, and play/pause can be bound (B825).** TF2 runs every bound key through its console. A menu action bound to a bare letter did nothing, because Windows refuses a bare letter as a menu shortcut, and a key bound to `demo_togglepause` did nothing at all. Every one-shot a key, an alias or a mouse button runs is now performed: camera mode, first and third person, the resets, screenshot and play/pause by the viewer itself, and every other menu action by clicking its item. The auto-repeat of a held CTRL or ALT chord bound to camera mode, first or third person, the resets, screenshot or play/pause runs nothing; a chord on a menu shortcut still repeats (B827, in *Known gaps*). The Escape key leaves full screen whatever the viewer's own key table gives it, and so does Shift+Escape.
- **The keys the viewer shows follow your binds, even ones made while it runs (B821).** A bind or alias run by a key or the console now reaches the menu's shortcut keys, the viewer's own key checks and the HUD's `%command%` key hints, as TF2's one bind table does. The menu registers only keys Windows accepts as shortcuts and names the rest in the log.
- **A config's saved cvars reach the settings, and the order is TF2's (B816, B811).** TF2 runs `config.cfg`, then `autoexec.cfg`, then the command line. The viewer's own saved settings now take `config.cfg`'s place (D264, the owner's choice): `config_default.cfg` and `config.cfg` keep their cvars below your saved settings, while `autoexec.cfg` and the command line reach them. A cvar typed in a config now reaches the settings, as one set at run time does. A cheat cvar on the command line, such as `+mat_wireframe 1`, now runs after your configs, so an `sv_cheats 1` in `autoexec.cfg` admits it. A replicated cheat is refused on the line. `--like` turns cheats on first when its sidecar holds a client cheat.
- **The launch line runs every `+command` as TF2's does (B824).** Each `+name` takes the one argument after it as its value, and none when that argument starts with `+` or `-`. So `+exec my.cfg`, `+alias` and `+toggle cl_showfps` now run, a `+quit` at the end of the line is no longer taken for a demo, and `+mat_picmip -1` sets nothing instead of -1. A lone `+` is a command with an empty name. A refused cheat's line still runs the rest of its statements, and a `//` starts a comment only outside quotes. A quote inside a setting's value is kept when the viewer stores it, as the console keeps it, and a viewer setting given in quotes on the command line drops its opening quote, and its closing one if an opening one was dropped, as a console set does (B831). For a negative value use the new `--set <cvar> <value>`, which takes the value whole. A `--like` sidecar is untrusted text, so it now sets its cvars through `--set`, which accepts a declared cvar only and refuses a value that would break its quotes or start a new line.
- **A config's UTF-8 byte order mark stays stripped, above Valve (B822, D265).** TF2 reads the mark as part of the first line, and the first command fails with `Unknown command`. The viewer keeps removing it, so a config saved by an editor that adds one does not break. This is listed in `docs/ABOVE-VALVE.md`.
- **`mat_wireframe` draws the map as TF2 does (B803, B808).** The world's brushes and brush entities (doors, `func_brush`) draw solid with their own materials and then with the wireframe over them, as TF2 does, and a face's outline is culled by its own stored plane, where the viewer derived a plane from the face's triangles. A model forced to another material, such as a gold corpse, now draws solid with that material, as TF2 does. Without a TF2 install, `mat_wireframe` now draws too: the viewer carries its own copies of the five wireframe materials TF2 ships, and uses them only when the game's files are missing (B833, above Valve).
- **A lost graphics device reloads the demo's precache (B814).** After the device is lost and the map is read again, the demo's models, sounds and corpse record are precached again, and the demo's sound schedule is kept. A looping sound that was playing can still end at the reload (see *Known gaps*, B819). No lost device was provoked in testing.

## Changes in 0.1.0-beta.70

None of these changes was verified by looking against a TF2 frame. Each follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all twelve test assemblies with no failures, then the UI suite with none failed (93 passed of 93, or 84 passed and 9 skipped where the skipped tests' local specimens were absent). The last merge's gate (B779) passed all twelve assemblies (core 3171, cli 75, logging 37, fonts 6, animation 5455, scene 5344, audio 672, presentation 1760, content 2178, corpus 273, rendering 1743, viewer 187) and the UI suite at 84 passed, 9 skipped, 0 failed of 93.

- **A model panel's face moves, as in TF2 (B779, B812).** The HUD's model panels — the spectator HUD's class portrait, the match doors and round sign, the freeze panel's and spectator bar's item panels — drew their model's face unflexed. Each now flexes the face with the weights its own draw computes, as TF2's panel draw does, so a class portrait's face takes the shape TF2's draw would give it. A panel now also loads its model when it asks for it, and every model a HUD panel can ask for is on the level's preload; before, the round sign, the match doors and a class's stock weapon shown when no carried item can be held could be missing (B812). Loads are now read one at a time, and a scrub or window change during a map load waits for it.

- **`mat_wireframe` is TF2's cheat setting, and a model now draws TF2's own wireframe (B788, B791).** A `mat_wireframe 1` in a config, on a bound key or on the command line is refused while `sv_cheats` is 0, as in TF2, and the log prints TF2's line; put `+sv_cheats 1` first, for example `tf2demoview <demo> +sv_cheats 1 +mat_wireframe 1`. Before, a config's line set nothing, and a bound key fell through to the viewer's own switch, so it toggled wireframe whatever `sv_cheats` said. The menu item and the default `CTRL+w` key still work without cheats, `sv_cheats 0` now clears a wireframe a config set as well as the menu's, and the viewer's own settings file keeps its value between runs. Under it, players, weapons and props draw the studio render's own wireframe material: flat cyan edges, unlit, with no fog and no depth test, so they show through walls. A model with a forced material, such as a gold corpse, keeps that material. The map's brushwork and doors still draw their own materials in wireframe fill (see *Known gaps*).
- **Nine more settings take effect as you set them (B790).** `r_lightmap_bicubic`, `mat_disable_bloom`, `r_shader_srgb`, `cl_drawmonitors`, `mat_force_tonemap_scale`, `cl_drawhud`, `r_3dsky`, `cl_detaildist` and `cl_detailfade` were handed to the picture once, when it was built, so a set made while a demo played changed nothing until the next load. Set in your config, at the console, in an exec'd cfg or on a key, each now reaches the picture at once, as in TF2, and the log names it. A live `cl_detaildist` or `cl_detailfade` still stays under a map's own cap and survives the next level load (see *Known gaps*).
- **A bullet's impact sounds and marks the surface as TF2's does (B796, B797).** A server's bullet that hits a static prop — a crate, a barrel, a sign — now makes the prop's impact sound and leaves its decal; the viewer dropped it. An impact TF2's own test refuses now makes no sound and leaves no mark either: that is one whose damage bits numerically equal the struck entity's team number, which for a plain bullet is RED's 2, and a disguised player's disguise team is asked too. A server impact that names no surface of its own sounds as the surface it hit, as TF2's does.
- **An impact takes its random numbers in TF2's order (B785, B786).** TF2 draws the ricochet's 1-to-10 number for every impact it accepts and only then tests whether the damage was a bullet; the viewer tested first, so a non-bullet hit's sound started one number early and could play a different wave, volume and pitch. A tracer's whiz also no longer clears a wave of `Bullets.DefaultNearmiss`, which TF2's never does. The numbers are still the viewer's own: no demo records TF2's (B503).
- **A HUD sound repeats between runs, and two sounds no longer share a stream (B784, B787).** A HUD sound's numbers were seeded from a hash .NET changes every launch, so the same demo sounded different each time, and every later sound of that script could be dealt a different wave; the seed is the name's stable hash now. An entity's sound at an entity of 64 or more shared its stream with another entity's at a later tick, and could share a patch record, so one's stop silenced the other's change; the tick and the entity now key one stream each. Every draw moves from beta.69's, and all of them remain the viewer's own (B503).
- **A sound whose script the level does not declare now plays nothing (B789).** TF2's emitter draws and plays nothing for a name no loaded script declares; the viewer played it with the wave and values its producer had drawn against another level's catalog. A change of such a sound no longer starts one of its own, and its stop no longer names the producer's wave, which could silence another voice playing it. The log says at debug level which script was missing.
- **A landing's sounds start and move at the landing's tick (B793).** When a landing's frame also read an earlier batch of sounds, the landing kept that batch's tick, so its own sounds started at the wrong moment and were placed where entities stood then. They now start and follow at the landing's tick.
- **A cvar typed in capitals now works, as at TF2's console (B791).** `CL_SHOWFPS 1` in a config, a bind or the console set nothing; a typed name is now found in any case and stored under the name TF2 uses, and `+DEMO_TIMESCALE 8` on the command line works like the lower-case one. This is every client cvar, not only the cheats. A key bound to `sv_cheats` also takes the key from a viewer default now, where it lost it.

## Changes in 0.1.0-beta.69

None of these changes was verified by looking against a TF2 frame. Each follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all 12 test assemblies with no failures, then 93 of 93 UI tests. The last gate before this release (B782): core 3166, cli 75, logging 37, fonts 5, animation 5455, scene 5270, audio 672, presentation 1662, content 2176, corpus 273, rendering 1725, viewer 186.

- **A point-of-view demo's spectator bar shows a tip, and training and coaching demos follow TF2 (B733).** In a recording made by a player, the bar's tip line now reads one of TF2's shipped tips, chosen from the class the recorder asked to play, as TF2's tip list does. In a training session the class label is empty, as in TF2. In a coaching demo the bar uses TF2's coach layout (`SpectatorCoach.res`) and shows the student's name, health, key hints and distance in meters. The student's Steam avatar is not shown, since a demo cannot carry it. Which random tip appears cannot match TF2's: TF2 draws from a global random stream that no demo records. No demo in our collection is a coaching demo, so that part is tested on synthetic data only. The test on a real recording reads a shipped tip on a point-of-view demo.
- **Random integers match TF2's library (B733).** The viewer's `RandomInt` now follows TF2's own: no number is drawn for a range of one value, and a number too large to divide evenly is refused and drawn again. 2,100 calls were compared equal against TF2's shipped library.
- **Soundscript waves are dealt and drawn when the sound plays, as TF2 does (B782).** A sound script with several waves picks one when the sound plays, from the waves still unused, and the volume, pitch, wave and sound level are drawn in TF2's order at that moment. When one wave is left, TF2 draws no number for the wave and neither does the viewer now, and a number it refuses is drawn again. Before, the viewer drew one number when it built the sound and took it modulo the waves left. A level change now stops the sound patches it forgets, such as a looping scrape or a medigun's heal loop, by name, as TF2 does when a level ends. On `cp_process_f12` all 2,629 explosions play one three-wave script with fixed volume, pitch and sound level, so every value this change moves is the same there either way. The random numbers are still the viewer's own, not TF2's (see *Known gaps*, B503).
- **Faces follow TF2's eye and teeth shaders more closely (B725).** No TF2 model uses the Eyes shader, and only Half-Life 2's models use the Teeth materials that carry a mouth flag, so the Eyes and `teeth_bump` changes affect only models from other games.
  - A face seen through water takes the water fog, as TF2's eye, teeth and Eyes shaders do.
  - Only a Teeth material that carries the mouth flag takes the mouth's opening, as in TF2.
  - The eyes' look-at target is one value shared by every face, as in TF2: a worn item on a player with flex controls sets none, a model panel's model with no flex controls sets none, and a corpse uses its player's target while that player is dead, a dormant player included.
  - The HUD's three model panels draw their model's mouth.
  - `teeth_bump`, a Half-Life 2 material, is lit per pixel as TF2's shader does it.
  - The Eyes shader's glint is drawn. By default it is the glint TF2 renders on the GPU (the viewer computes it on the CPU to the same values, apart from a rare rounding tie); `r_glint_procedural 1` (default 0, set in your config) selects TF2's other glint instead, the one TF2 makes on the CPU with that setting, and `r_glint_alwaysdraw 1` (default 0) draws it on every eye however small, instead of skipping an eye under 20 pixels. Both are read from your config and from the command line, and a change made while a demo plays reaches the picture. No TF2 model names an Eyes material, so these change no TF2 player.
  - Under `mat_wireframe`, the Eyes glint is skipped, as TF2 does; the rest of the wireframe is still not TF2's (see *Known gaps*).
- **Other changes since beta.68:** two more face-shader behaviors were checked against TF2 and need no change: the shaders take no static light from a color mesh, and EyeRefract's packed binormal reads the same value as ours (B725).

## Changes in 0.1.0-beta.68

None of these changes was verified by looking against a TF2 frame. Each follows TF2's source and is held by tests, some of them on real recordings. Each merge in this release passed the merge gate: all 12 test assemblies with no failures, then 93 of 93 UI tests.

- **A player's team comes from the player's own entity (B65).** One player on BLU could be drawn in the RED skin. TF2 reads a player's team from the player's own entity, while the viewer took it first from the scoreboard's copy, which the server refreshes only every 0.1 seconds and which can read 0. The viewer now uses the entity's team and falls back to the scoreboard only for a player whose entity sent none. On `rgl-pug-2026-08-10-pov` one BLU player drew red for three ticks, and on `demostf-pl_upward_f12-1491354` all 18 players kept their old team's colors for six ticks after the halftime swap. The overhead markers and the recorder's own team read the team the same way.
- **An ubercharged player draws in the invulnerable skin, and a server can force a skin (B776).** TF2 adds two to the skin number of an invulnerable player; the viewer drew the normal team skin. A player whose invulnerability is set to stay hidden unless damaged shows the invulnerable skin only for two seconds after taking damage, as in TF2. An ubercharged disguised spy no longer draws the disguise mask. A server plugin can also force a player's skin, and a demo carries that setting. A forced skin now wins over every other rule, as in TF2.
- **Worn items and their particle effects follow TF2 (B69).**
  - An item with one root bone that matches nothing on the wearer, such as the spellbook, no longer lands at the wearer's feet. TF2 places it from the middle of the wearer's hull, and the viewer now does the same. A worn item on a corpse and a sapper stand where TF2 puts them, a sapper at its building instead of at the build point. Worn items are lit from the wearer's middle, as in TF2.
  - Unusual and other particle effects on worn items and weapons are drawn. While the demo stops updating a player, the player's item effects stop, as in TF2, and are made again when the player returns. An unusual that TF2 places on the head follows the head. A weapon's extra pieces hold the weapon's effects when it has any, and in first person a weapon's effects sit where the first-person weapon is drawn. A stopped effect is removed at once, and a seek to a moment with an effect running builds it.
- **Animated props pick their frame as TF2 does (B60).** A one-shot animation was drawn up to one frame ahead because the viewer rounded the frame where TF2 truncates it. A looping animation blended its last interval back to its first frame, where TF2 blends toward its last frame. Both now follow TF2's arithmetic.
- **The small ammo pack's pause is not a bug (B60).** The pack stands still for a tenth of a second once per three-second turn. Valve's own model does it: its second frame repeats its first, so one interval of each turn has no motion, and TF2 plays the same pause, so the viewer keeps it.

## Changes in 0.1.0-beta.67

Gate for this release (every test executed, 0 failed): core 3125, cli 75, logging 37, fonts 5, animation 5450, scene 4931, audio 671, presentation 1586, content 2172, corpus 267, rendering 1689, viewer 183; the UI suite at 93 counted as 93 passed, 0 skipped and 0 failed.
None of these changes was verified by looking against a TF2 frame, except the war-painted launcher on the freeze panel (B754), compared with TF2's own panel.

- **Demos recorded by a player connected to a SourceTV relay now play as SourceTV, with a free camera (B775).** The PC Gamer 2008 tournament demos (`pcgs_4k-vs-tcm-28092008-badlands-srctv` and `pcgs_tcm-vs-crack-28092008-badlands-srctv`) were taken for point-of-view demos: the camera was stuck at one fixed point (the centre of `cp_badlands`) and the free and chase cameras were refused. Such a client writes its own view into the demo, (0, 0, 50) in all 29,059 packets of the first one, and the viewer treated any non-zero view as a recording of what the recorder saw. They now play as SourceTV: the free camera, the chase camera and first person of any player all work, on every protocol, because TF2 decides by the SourceTV flag in the server info and not by the recorded view. First person sits at the player you are watching, not at the relay's view. Tests on both demos read the camera refusal and the first-person eye; the picture was not compared with TF2.
- **Weapons and HUD item panels in war paints (B754, B751, B755, B756, B757, B758, B759, B760).**
  - A weapon with a war paint is drawn in its paint, as TF2 draws it: the paint kit's pattern, colors and stickers are composited on the GPU and bound as the weapon's texture. Its name, grade and collection are read, and the item panels color a war-painted name by its grade. One painted launcher on the freeze panel of `rgl-pug-2026-08-10-pov` matched TF2's own panel in pattern, colors, sticker placement and name color.
  - The freeze panel and the spectator GUI now have TF2's item panel: the killer's non-stock weapon or powerup, and the items of the player you are spectating (refreshed every eight seconds and when you change target). An owned item reads no string attributes, as in TF2, so its meter label and minimum-mode offset come from the slot's defaults.
  - The HUD names an item the two ways TF2 does, and a demo item is named at normal quality.
- **The freeze panel is TF2's (B748, B738, B752, B753).** It is built from the installed `FreezePanel_Basic.res`, shows the killer over the freeze cam, and its nemesis line is read. The freeze frame is held in place of the 3D view, and a `--shot` taken inside a held freeze frame takes it instead of waiting forever. The callouts to the recorder's gibs and ragdoll exist, but TF2's stock `FreezePanelCallout.res` hides every control, so only a custom HUD shows them.
- **A POV recorder's observer cameras are TF2's, and so are the SourceTV cameras' targets (B745, B747, B746).** The death cam, freeze cam, chase, in-eye and roaming views of a point-of-view recording are TF2's own. The SourceTV chase and in-eye cameras follow their target as it is drawn, interpolated while playing. A dead target is orbited at his first gib, and a decapitated recorder's death cam looks out of his own head.
- **Decapitation, gibs and custom models (B762, B746, B763, B765, B766, B767, B768).**
  - A decapitated corpse throws its class's head as a simulated piece and draws its body with the head gone, with TF2's decapitation sound and blood; a guitar smash scales the neck.
  - A player with a custom model is drawn as that model, at its offset and angles, dies as it and breaks into its pieces; the recorder is hidden from himself but keeps his cosmetics; the overhead icons are built. A robot's model is loaded.
  - A ghost is drawn as the ghost with its enlarged head, bare-handed. A spy disguised as a dispenser, crouched on a held ground entity, is drawn as the dispenser in the other team's skin, and his gibs break from the model he was drawn as. A player's ground entity is now the handle the client holds.
- **Wearables and weapons follow TF2's draw rules (B769, B770, B771, B772).** A control-stunned player's weapon is not drawn. A wearable tied to a weapon draws with that weapon. A viewmodel wearable draws on the viewmodel, never in the world, and a monitor view answers the vision filter.
- **The fog and the soundscape are the local player's (B544).** They were taken from whichever player the entity walk reached. They now follow the recorder, or the SourceTV client's own entity.
- **The HUD's panels tick as TF2's do (B774, B709).** The HUD's tick list runs tail to head, each panel on TF2's interval, so the team bar and the unlock countdown tick on schedule and the item effect meter ticks while hidden. The flag, payload, robot destruction, training and Pass Time panels tick on TF2's intervals whether or not they are shown. A capture pulse's defender delay is fixed when the pulse starts, so a jump no longer changes it.
- **`mat_bumpmap` and `mat_phong` changes reload the models (B720).** As in TF2, a change reloads every model: its bump flag is decided again, its decals are removed and the static props' color meshes are rebuilt, whether it came from your config, a key, the console, `exec` or the menu. A non-skin model's environment map and a world face's bump-less `$normalmapalphaenvmapmask` now follow TF2's shader.
- **`+mat_specular` and `+mat_fullbright` on the command line now take effect (B671).** They were logged and drew nothing because the session held no device when they arrived. A key or the console now takes the menu's route, and the menu records both as ConVars.
- **Animation is closer to TF2's.**
  - A frame pair is TF2's: one section, one walk, blended per track (B620). Each corner of a blend grid finds its own frame, and real-time and gesture sampling follow (B742, B743). The frame blend, slerp and lock weights are TF2's (B614, B629, B630, B628), and a lock whose end bone the build leaves out is not taken.
  - The main sequence is composed onto the bind as TF2 does it (B740), and a sequence flagged to blend in world space does so (B741). A remapped pose is seeded through the base's bones (B621), and a gesture is translated once, with the weapon it started under (B619).
  - No IK rule is solved on a ragdoll (B616) or a NextBot (B739), and a scaled model keeps its lock brackets (B623).
  - A paused viewer poses every frame, so jiggle bones keep moving on real time (B744, B615). Between ticks a player's eye angles interpolate and his feet turn once a frame from his drawn eyes (B749, B750).
- **Particles, sprites and monitors (B734, B736, B737).** Sprites, trails, ropes and impact emitters are sorted with the other translucent things in the main view and in the sky, water and monitor views. Client-side effects such as tracers and impact glows age once per view that draws them, and every active camera screen renders its monitor view.
- **Other changes since beta.66:** a zeroed light-cache entry in a shadow draw is closed as TF2's own behavior (B735), the report of the mid capture point vanishing (B74) and the render pre-pass report (B673) are closed with regression tests, and attribute de-duplication and matrix concatenation follow TF2's order of operations (B612).
- **Behind the scenes.** A piped UI-suite run keeps its whole output in a file, a corpus test run uses the committed collection unless a full run is asked for, and the item panel's color, label, icon and image branches are covered by tests (B759).

## Changes in 0.1.0-beta.66

Gate for this release (every test executed, 0 failed): core 2973, cli 75, logging 37, fonts 5, animation 5411, scene 4437, audio 671, presentation 1532, content 2101, corpus 248, rendering 1664, viewer 183; the UI suite at 93 counted as 93 passed, 0 skipped and 0 failed.
None of these changes was verified by looking against a TF2 frame, except the black player models (B735), checked by viewer screenshot before and after.

- **Player models are no longer drawn solid black after you switch the spectated player while paused (B735).** Paused on `z1800.dem` at tick 20000, pressing Space for first person and MOUSE1 to switch target drew the players newly in view black until you pressed Play. Drawing a player's shadow was wrongly starting that player's light history from zero. As in TF2, a shadow draw no longer touches a model's lighting, so the players are lit at once. A screenshot of the same steps on the fixed build shows them lit.
- **Sound now pans per ear, as TF2's headphone setting does (B724).** TF2 opens its sound device as headphones by default, and the viewer now uses its panning law, with each ear its own volume that ramps on its own, instead of a simple left-right balance. A sound at the view entity's own position plays 12 units ahead in both ears, and a sound turns mono (both ears the same) inside its model's radius. A map's ambient soundscape loop is 0.9 in each ear, as in TF2.
- **Every sound follows its entity every frame, and every one can be changed (B724, B731).** A sound's volume and pan are worked out again each frame from where its entity is now, not only for loops. A soundscape loop and a proximity voice are re-spatialised each frame too, so a hum you walk around moves across your ears.
- **`snd_surround_speakers 2` pans as two speakers, as in TF2 (B724).** The default (-1) stays headphones. A sound carrying TF2's `SND_SPEAKER` flag (from a map microphone) is carried through and left out of the ears' sum, and a speaker sound that loops is refused, as in TF2. Music (soundlevel 0) is summed to both ears at 1.8, and a local weapon sound is 2 dB louder, as in TF2. No demo in our collection carries a speaker sound: none of 352,278 sounds in 25 demos did (docs/RISKS.md, B724).
- **There are now 64 dynamic and 64 static sound channels, and a new sound steals one as TF2 does (B730).** Past 128 voices a new sound used to be refused; now TF2's own channel pick runs: a source's own busy channel, voice and stream channels never stolen, the quietest of five copies of one sound stolen first, then the first free channel. `voice_steal` is read from your config. Map soundscape loops take static channels, as in TF2.
- **Sounds with a start delay now wait, and a loop that starts again is left playing (B732).** A sound the server times ahead or behind now starts at that moment, and one that starts part-way in plays from there. `snd_delay_sound_shift` is a setting. Before, every sound started at its own tick, and a loop started again on the same source was restarted.
- **Voice chat in a demo now behaves as in TF2 (B549).**
  - The HUD lists who is speaking, newest at the end, with a team-colored row and the voice icon, as TF2's voice status panel does.
  - A speaking player has the white speaking label above their head, in TF2's red and blue icons, drawn after the effects and before the viewmodels. `mp_show_voice_icons` is read.
  - Every other sound is turned down while anyone speaks, as TF2's `voice_overdrive` does (halved by default, over 0.4 s). A new voice-init message in the demo stops every voice at once, and jumping ahead does not snap the lowering.
  - `cl_voice_filter` is now read: voice is dropped from any speaker whose name does not contain it (the match is case-sensitive, as in TF2). Changing it silences what the old setting started.
- **Particle effects are now sorted with other translucent things (B734).** Each particle effect used to be drawn after all the translucent models. As in TF2, each effect is its own translucent object, sorted back to front with the others in the main view, and the sky, water and monitor views now do the same in their own walks. The translucent and particle passes took 0.193 ms of render thread time on `f12` at tick 30000, against 0.149 ms before (docs/measurements/2026-11-14-b734-particle-interleave.md). Impacts, sparks, sprites, strips and beams are still drawn after the walk (see *Known gaps*).
- **The spectator bar names the demo's map and shows its keys (B733).** The stock spectator bar used to read the placeholder `map: cp_bridge`, `%tip%` and `Press [ %changeteam% ]`. It now shows the demo's own map, as on `cp_process_f12` ("Map: PROCESS F12"), TF2's SourceTV tip every 10 seconds, and the key bound to each action from your config, such as `[SPACE]`, `[MOUSE1]` and `[ALT]` for Auto Director.
- **The spectator target ID shows health, and control points paint over the bar (B546).** The in-eye target's health number appears ("150 : GUMMO" on `f12`), and the control-point icons are no longer covered by the stock bottom bar.
- **A model with no meshes draws nothing, not TF2's ERROR model (B158).** The winner-stage camera rig on `cp_process_f12` (`comp_stage_cam.mdl`) declares no meshes and used to be replaced by the ERROR model. 7 models in TF2's files declare none.
- **The load says more when the map is missing (B556), and the log reports the decode (B613).** The status bar keeps the reason a map is missing instead of a bare "map not found". While a demo decodes, the log writes a line at each tenth, naming the demo, with the seconds elapsed; on `f12` the longest gap in the log was 20.2 s, where the decode used to be silent for 252.4 s (docs/measurements/2026-11-13-b613-load-phases.md). The decode itself is not faster. A UI test that is refused a click or key now names who holds the foreground (B230).
- **A POV recorder's eyes look along its view, and a dormant player is still looked at (B725).** The recorder's eyes follow its view angles and sit at its eye height, and a player out of view is still found by the eyes' look-at. The Eyes, EyeRefract and Teeth shaders draw as TF2's do.
- **A reused entity slot starts fresh (B727).** A rocket, sticky bomb or ammo pack that takes a slot, and a player who reconnects into one, no longer carries the old occupant's pose, animation queue, shadow or minigun spin.
- **A rewind rebuilds entity state over several frames (B727, D257).** A jump back rebuilt the 133 ticks before its target in one call, a median of 231 to 274 ms on `f12` (docs/measurements/2026-11-13-b727-rewind-rebuild-cost.md). It is now spread over drawn frames, so a drag of the scrub bar no longer stalls on each event.
- **Animation cycles match TF2 (B726, B729).** A server-animated entity's cycle is used as received, not clamped, and a child hung on a parent's attachment now stands on the parent's state of the same frame whatever the list order.
- **Environment-map masks and material flags are read as TF2 reads them (B720, B728).** A world face's `$envmapmask` is sampled at its own coordinate (38 shipped world materials), a model's mask is sampled (122 shipped model materials), and `mat_specular 0` takes reflections away only where TF2 does. A material flag such as `$nocull` is read as TF2 reads it, and a value that is no clean number no longer rejects the whole material: 8 shipped materials were refused before.
- **Other changes since beta.65:** `mat_phong 0` removes the skin shader's half-Lambert (B720), a model's directional light sits 10000 units from its lighting origin (B721), a vertex-lit model material is lit per vertex (B722), a render-to-texture shadow redraws when the posed cycle changes (B723), 3D views take Direct3D 9's pixel centre (B686), a VGUI texture is sampled half a texel in (B553), `r_lightmap_bicubic` and `r_ambientboost` are read (B679, B672), and the brush clip follows the engine's tree walk (B681). A jump now skips sound as the engine's demo skip does (B550).
- **Behind the scenes.** The decode allocates less: the timeline build on `f12` allocated 30,182 MB before and 8,026 MB after (73% less, frames, tracks and players unchanged), and the retained checkpoint heap fell from 1,255.9 MB to 758.0 MB (docs/measurements/2026-11-14-f12-decode-allocation.md, docs/measurements/2026-11-14-f12-checkpoint-reading-list.md). The project's editor hooks run through one dispatcher.

## Changes in 0.1.0-beta.65

Gate for this release (every test executed, 0 failed): core 2934, cli 75, logging 37, fonts 5, animation 5410, scene 4123, audio 383, presentation 1434, content 2039, corpus 244, rendering 1583, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
None of these changes was verified by looking against a TF2 frame. One was checked in TF2 itself: pausing a demo freezes every particle, which the viewer already does.

- **Parts of a particle effect that TF2 starts after a delay now wait for it (B564).** 114 of TF2's 9,290 child effects carry a start delay, all of them unusual-hat and taunt effects such as ocean swirl, autumn breeze and electropulse. Before, they all started at once. They now start after their delay, as in TF2.
- **A sound named as a plain .wav or .mp3 file now plays (B569).** When an animation or the HUD names a sound by its file name instead of a sound script, the viewer plays that file, as in TF2. Stock TF2 class animations use none, so this mostly matters for community models.
- **Static props no longer animate (B560).** A static prop (the props that are part of a map) stands still, as in TF2. Every static prop on TF2's own 239 maps is a single-bone model, so nothing changes there.
- **The three remaining surface sound keys are read (B563).** Break, strain and rolling sounds are read and loaded with the other seven, as TF2 does. Nothing you hear changes.
- **Behind the scenes.** Loading a demo no longer hands the game install to the frame from a background thread (B603), and a rocket's trail track is found once rather than every frame (B588).

## Changes in 0.1.0-beta.64

Gate for this release (every test executed, 0 failed): core 2934, cli 75, logging 37, fonts 5, animation 5409, scene 4118, audio 383, presentation 1420, content 2031, corpus 244, rendering 1583, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
None of these changes was verified by looking: no viewer capture was taken beside a TF2 frame.

- **Water reflections and refraction now draw their own props, effects and translucent world (B711).** Each water view works out for itself what it can see and draws its own models, particles, sprites, ropes, beams, sprite trails, detail props (grass and the like), shadows and translucent surfaces, and its own glows. A reflection used to show the main camera's list, so things outside your view, or seen differently from the mirrored camera, were missing or drawn from the wrong eye. As in TF2, a prop's fade is measured from the view that draws it.
- **A camera screen (monitor) draws its own scene (B711).** The picture on a `point_camera` screen now has its own water views, props, effects, sprites, ropes, detail props, shadows, glows and translucent world, as in TF2, and a camera that is under water lends the main screen its under-water tint.
- **The 3D skybox draws its own effects and translucent world (B711).** The sky view now draws its own particles, sprites, ropes, glows, translucent surfaces, overlays and water sides instead of borrowing the main view's, and anything it draws fades from the sky camera's eye.
- **Every active camera screen renders, not just one (B715).** A map with several `point_camera` entities now draws each active one, in TF2's order, as `DrawMonitors` does. A map with two cameras was not captured, and none in our collection is known to have two.
- **Glows and entity fades are worked out per view (B716).** A glow (a sun or lamp flare) is read and re-issued view by view, so a flare seen in a monitor and in the main view no longer shares one answer, and each view fades entities from its own eye.
- **Entities fade by screen size, as in TF2 (B717).** An entity that is small on screen fades out, the smaller of the distance fade and the screen-size fade, as TF2 does for any model. `r_screenfademinsize` and `r_screenfademaxsize` are read from your config and also fade static props. TF2 marks both as cheat cvars, so they need `sv_cheats 1` (see the next item).
- **Cheat cvars need `sv_cheats 1`, as in TF2 (B718).** A cvar TF2 marks as a cheat, such as `cl_drawhud`, `mat_fullbright` or `r_screenfademinsize`, is now refused from a config, the console or the command line while `sv_cheats` is `0`, with TF2's own message in the log. Put `+sv_cheats 1` before it, for example `+sv_cheats 1 +cl_drawhud 0`. Setting `sv_cheats` back to `0` returns them to their defaults. The viewer's own keys and menus still set them.
- **A texture that is missing is TF2's error texture (B713, B714).** The magenta-and-black chequer is now TF2's own, twice as fine as before (check size 4, not 8), and its black squares are half transparent as in TF2. It is what every missing texture slot binds (detail, bump map, mask and the rest), and a material that does not load is TF2's error material, drawn unlit. A material that loads but has no base texture draws white, as in TF2. A model looks no further once one material file loads.
- **A material marked `$translucent` over a texture with no alpha now draws opaque (B713).** TF2 blends such a material only when its texture has alpha; the viewer blended every one.
- **The under-water overlay is TF2's (B660, B661).** An overlay material that fails to load draws as the error material, and one that is not a refract material draws as a plain rectangle, as in TF2.
- **Sprites ramp their size and brightness, and attached sprites follow their entity.** A sprite whose scale or brightness changes now eases to the new value over the time the server sends, as TF2's does. A sprite attached to an entity is placed by that entity, as in TF2. A sprite on a viewmodel is not drawn in a water reflection, as in TF2.
- **A jump to a tick rebuilds particles on worker threads (B708).** The landing's particle time fell from 592 and 656 ms to 365 and 417 ms, and the landing frame from 1,140 and 1,237 ms to 763 and 979 ms, on `z1800.dem` at tick 20000, two alternated pairs on one machine (docs/measurements/2026-11-08-landing-replay-on-workers.md). The wait is shorter, not gone: one effect's replay is still sequential.
- Behind the scenes, corpse physics allocates less each step: 0.88 to 0.78 MB and 0.86 to 0.73 MB a frame in steady playback, two pairs (docs/measurements/2026-11-08-ivp-scratch-reuse.md); nothing visible changes.

## Changes in 0.1.0-beta.63

Gate for this release (every test executed, 0 failed): core 2923, cli 75, logging 37, fonts 5, animation 5396, scene 4028, audio 383, presentation 1396, content 2006, corpus 244, rendering 1538, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
One pair was compared by looking: f12 in-eye on Beleleu, the viewer at tick 6652 beside TF2 at its demo-UI tick 6662. TF2's demo UI runs about ten ticks ahead of the players it draws, so these are the same moment. Both show the demoman on the ledge, the scout firing, and the scout's shaped shadow stretching down and to the right across the grating. Nothing else here was verified by looking against TF2: the blob, corpses, the monitor, sky and reflection views, and the settings.

- **Shadows past the limit become TF2's soft round blob, not nothing (B702).** When more shadows are wanted than `r_shadowmaxrendered` allows, or the shadow texture has no room left, the rest are drawn as the round blob (`decals/simpleshadow`) instead of disappearing. The limit is now read from your config (default 32; the owner's TF2 config sets 160).
- **`r_shadowrendertotexture 0` no longer turns shadows off.** As in TF2, every shadow becomes the simple blob, cast straight down. `cl_blobbyshadows 1` (read from your config, default 0) makes players cast the blob from their collision box, straight down. beta.61's note that `0` turns the shadows off was wrong.
- **`r_shadows 0` now turns every shadow off, as in TF2.** The viewer used to ignore it, so a config that sets it (mastercomfig's lower presets do) still showed shadows.
- **Entities the server marks `EF_NOSHADOW` or `EF_NORECEIVESHADOW` now cast or receive no shadow.**
- **Dead bodies and gibs now cast shadows.** A corpse casts from its physics body. Its shadow is redrawn on every physics update while any part of it moves, as in TF2. Once the body comes to rest, the shadow and the corpse's own culling use the body's exact resting box.
- **A corpse comes to rest by the clock, as in TF2.** A body still for five seconds is put to sleep, timed by game time rather than by counting physics steps, and never when the physics has already frozen it.
- **Shadows follow the entity.** They fade with an entity's fade or cloak. Sentries, doors and other animated props are redrawn as they animate. The Halloween bosses switch between the blob and a full shadow by distance, as in TF2; the tank's shadow is always full.
- **Shadows are worked out separately for each view, as TF2 does.** The monitor (camera screen), the 3D skybox, water reflections and the main view each get their own. Moving doors and platforms now show their shadows in water and monitor views too.
- **A jump to a tick poses players the same way every time (B712).** A sequence a player was leaving used to fade in from the moment the viewer noticed the change. After a jump, that could be 99 ticks late, so whichever pose the last skipped frame showed could freeze on screen, and two launches could differ. As in TF2, the fade now runs from the last time that sequence was current.
- **A water reflection draws the map from its own mirrored camera (B711).** It used to reuse the main view's culled map, so a reflection could miss a ceiling or wall the main camera was not facing. As in TF2, the other water views (refraction, under-water) still share the main view's map.
- Behind the scenes, shadows are redrawn only when something moves and the shadow texture keeps its contents between frames; nothing visible changes.

## Changes in 0.1.0-beta.62

Gate for this release (every test executed, 0 failed): core 2918, cli 75, logging 37, fonts 5, animation 5390, scene 3966, audio 383, presentation 1386, content 2006, corpus 244, rendering 1524, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
None of these changes was verified by looking: no viewer capture was taken beside a TF2 frame.

- **Shadows now fall on doors, platforms and other moving brush pieces (B702).** Brush entities (doors, platforms, `func_brush`) receive the render-to-texture shadow as well as the world, through Valve's own receiver cull. **Static props (crates, barrels) and other models take no such shadow, and that is TF2's behavior:** the engine's model-shadow pass draws no mesh on a model (docs/findings/107-render-to-texture-shadows.md). beta.61's note that props were a gap was wrong.
- **A cut-out caster now casts by its texture's alpha.** A shadow caster with an alpha-tested material (a cut-out material) used to cast solid; it now casts the shape its texture's alpha leaves, as TF2 does.
- **A shadow's caster is drawn at its shadow level of detail.** As in TF2, a player casts from LOD 6 (1421 triangles for the scout, against 7814 at full detail), so shadow outlines match TF2's.

## Changes in 0.1.0-beta.61

Gate for this release (every test executed, 0 failed): core 2918, cli 75, logging 37, fonts 5, animation 5390, scene 3945, audio 383, presentation 1386, content 1998, corpus 244, rendering 1520, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
The cost figure is from the viewer's Debug build with `--measure 20` on `cp_process_f12` (`f12.dem`, `--tick 5970 --first-person`, `+fps_max 0`, window off screen), one run with shadows on and one off. The picture was looked at with `--shot` at tick 5970 from above a soldier, with and without `r_shadowrendertotexture`; no TF2 frame was beside it.

- **Players, buildings, projectiles and dropped items now cast shadows (B702).** They are the shaped, render-to-texture shadows TF2 draws with `r_shadowrendertotexture 1`, which TF2's shipped config and most players' configs set. They fall on the map's floors, walls and displacement terrain. The map's `shadow_control` entity sets their direction, color and length, as in TF2. Cost: about 0.7 ms a frame in a busy fight, 162 fps on against 185 off (docs/measurements/2026-11-08-shadows-frame-cost.md).
  - **Setting:** `r_shadowrendertotexture` defaults to `1`. `r_shadowrendertotexture 0` turns the shadows off, as in TF2 (put it in your config or on the command line).
  **Not done:** shadows do not yet fall on doors, platforms and other moving brush pieces, nor on static props such as crates and barrels; see *Known gaps*.

## Changes in 0.1.0-beta.60

Gate for this release (every test executed, 0 failed): core 2915, cli 75, logging 37, fonts 5, animation 5390, scene 3876, audio 383, presentation 1383, content 1984, corpus 244, rendering 1519, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
Frame-rate figures are from the viewer's Debug build with `--measure` on `cp_process_f12` (`f12.dem`, `--tick 5800 --spectate Beleleu`, `+fps_max 0`), in frames per second, second by second. Live TF2 was read off its own `cl_showfps 2` at the ticks it reached. Brightness figures are on `cp_process_f12` at the far camera, the mean of one box against live TF2 at the same camera. HUD changes were looked at with `--shot`, and each says whether a TF2 frame was beside it.

- **The first seconds of a fight are 2 to 3 times faster.** The runtime kept the fight's code in its instrumented (profiling) tier, because it waits for 100 ms with no new code before promoting anything and a fight keeps reaching new code. `tf2demoview.runtimeconfig.json` now sets the call-counting delay to 0. Same binary, alternated, `--measure 8`: the fight ran 36 to 78 fps with the 100 ms delay and 104 to 201 fps with none. Whole-run wall clock was 241 s and 250 s with the delay against 251 s and 231 s without, so load time is unchanged. A 20 s run's steady state is unchanged (188 to 260 fps against 199 to 258) (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  Against live TF2 at the same player (149 fps at tick 5970, 119 fps at tick 6104), the fight is now within about 10 to 25%; it was 2.5 to 3.2 times slower before (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md). Nothing drawn changes. Turning off tiered profiling instead made steady state about 25% worse, so it was not taken (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  **Not done:** the numbers are from one machine and a handful of alternated runs. TF2 still does work every frame that this viewer does not: dynamic shadows and the flashlight (B702), anti-aliasing (B701) and shell casings (B704), so the comparison flatters the viewer.
- **`cl_threaded_bone_setup` now defaults to 1, above Valve's 0 (D248).** TF2 ships it at 0 as a developer-only variable ("currently crashes"). The viewer now poses the frame's models on worker threads before the draw loop starts. Three alternated pairs on the fight: camera pose 0.3 to 0.7 ms lower in every fight second, frame rate 3 to 15% higher (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md). The bones drawn equal a serial run's, held by a test. **To turn it off,** put `cl_threaded_bone_setup 0` in your config or on the command line (docs/ABOVE-VALVE.md; `--help` and the user guide list it). The picture is the same either way.
- **A fight frame builds less garbage and does less work.**
  - **Allocation:** on the fight it fell from 2.61 MB to 2.05 MB a frame, and the garbage collector's pause from 1.01 ms to 0.66 ms; the "before" run was taken under a profiler, so its frame rates are not a paired comparison (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md). Four sources were fixed: studio decal projection, boxed player enumerators, the worn-item schema lookup and a per-frame string rewrite of particle material names.
  - **Beams:** they are now culled the way TF2 collates them, by each beam's own bounds against the world pass's views, rather than all 211 being built; `build/entities/beams` in the fight is 0.69 to 0.83 ms, against 1.0 to 1.3 ms before (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  - **Detail sprites:** they are built only for the leaves in view, as TF2 does; on `f12` at tick 5000 in first person, camera detail went from 0.57 to 0.39 ms and the camera's set-up from 1.44 to 1.24 ms, one A/B pair (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  - **Scrub bar:** its tick is kept instead of asked of the control on every read; the frame went from 7.25 ms to 7.00 and 6.74 ms on a machine under background load (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  - **Beam strips:** a repeated strip list is reused, taking beams from 0.63 to 0.57 ms (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  Drawn output is unchanged for all of these. **Not done:** the sprite and scrub-bar frame figures are single runs and partly noise, so call them small gains.
- **A moving model's light now eases over time, as TF2's does.** The engine averages each cube face and each light slot's color toward the new state each draw (`r_lightaverage`, `r_lightinterp`). A light that left a model fades out instead of vanishing, and past `r_worldlights` a light folds into the cube alone. The viewer used each frame's raw light, so a player walking past a lamp changed brightness in one frame. Through real walks on `cp_process_f12` and `cp_granary` the drawn light follows the engine's recurrence, and with `r_lightaverage 0` each draw is its raw state exactly (docs/RISKS.md, B676). A skip back clears the history, as a reload does in TF2. `r_worldlights` is now honored too. **Not verified by looking:** the easing was checked by numbers only, not against a TF2 capture.
- **The lamps and reflections on `cp_process_f12`'s pipes now match TF2's.** This is the white-pipes patch beta.59 listed as not done.
  - **Surface lights and spotlights:** surface-emitting lights now reach a model. A spotlight that loses a light slot now folds into the cube, taking the fringe without the extra cosine that had made every folded spot too dim. Lights beyond the engine's visibility gate are no longer traced.
  - **Brush-face reflections:** a brush face reflects about its own normal and its own cube. Before, all of them reflected about straight up, and a pane reflected whichever cube the last run bound.
  - **Static props:** a static prop is lit from its handle and no longer asks the light cache for an answer it throws away, which spent the cache's miss budget and evicted entries moving models use. A rolled static prop's lighting point takes its whole rotation.
  - **Result:** at the far camera the patch reads 241.1 against TF2's 241.7 on Vulkan and 228.1 on D3D9, and the upper pipe top 351.4 against 358.1, before 326.5 (docs/measurements/2026-11-03-b669-pipe-traces-live.md).
  **Not done:** a small residue remains on these pipes, and the cube's residual in the bounce is filed (B683).
- **A skip no longer freezes the window for seconds, and a step back is instant again.**
  - **Why:** the viewer used to run a whole skip in one call and answer nothing; on `z1800.dem --tick 20000` that was one drawn frame of 6547 ms, and the longest reply to another program 6491 ms. A skip now spreads over frames as TF2's does, drawing in between: the same seek takes 38 drawn frames, the largest 1155 ms, the longest reply 1258 ms (docs/measurements/2026-11-04-skip-across-frames.md). Corpses stay held through a walk, and decals replay inside it.
  - **Trade:** a seek now plays visibly as a fast-forward and takes about twice as long in all, roughly 6.5 s became 12.7 s on that seek (docs/measurements/2026-11-04-skip-across-frames.md). `--shot`, `--measure` and `TF2VIEW_PLAY_SHOTS` wait for the landing.
  - **Rewind:** beta.53 made every step back read from tick 0. After the opening, a step back shows its tick at once again. TF2 itself reloads to go back; rewind is this viewer's own and is listed in docs/ABOVE-VALVE.md with a test (D246).
  **Not done:** a corpse catch-up can still hold one frame for seconds with no paint or input on the slowest recording (B708).
- **A likely cause of a crash in the renderer's native calls is fixed.** Silk.NET's `ref ComPtr` overloads take an address without pinning it, so a `ref` to a field of a heap object goes stale when a collection moves the object. The viewer now pins those calls, and every render target goes through one by-value bind. CI's access violation in `PSSetConstantBuffers` has this shape, but the viewer itself never reproduced it, so the link is an inference (docs/measurements/2026-11-04-unpinned-comptr.md, B706).
- **More of the match HUD from the demo's own data (B709).** The control-point icons now draw, with their capture flash, swoop, white pulse, unlock countdown, point timer and progress teardrop. So do the team portraits bar, the payload track, cart and status teardrop, the CTF flag panel and its outline animation, robot destruction, the Pass Time panels, the training panel and the arena capture countdown. Several appear only when the demo carries the state.
  - **Beside TF2's frame:** control-point positions, owners and locks match on `cp_process_f12`, and robot destruction's scores and robot icons match on `rd_asteroid_bots` (docs/RISKS.md, the B709 entries).
  - **Other fixes:** the spectator top bar now draws every time on `cp_process_f12` where it sometimes did not; the round counter's plate and dots now appear; the waiting label no longer clips at 1280 by 720; the countdown announcer lines play; and a capture zone whose bounds sit in entity space is now placed by its angles (docs/RISKS.md, the B709 entries).
  **Not done:** the arena, Pass Time, training, CTF-carry and payload-hill states are held by hand-built tests and not compared with TF2. Mann vs. Machine, special delivery, power-up and vcd scenes are parked until a specimen exists (D247).

## Changes in 0.1.0-beta.59

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5390, scene 3488, audio 383, presentation 1334, content 1917, corpus 242, rendering 1477, viewer 163; the UI suite at 84 counted as 76 passed, 8 skipped and 0 failed.
Brightness figures are on `cp_process_f12` (live TF2 and the viewer at the same camera, 1280 by 720, mean linear luminance of one rectangle, times 1000); the `koth_toxic` vat figures are RGB at one pixel at the same camera. Changes matched against a TF2 capture say so, and so do the ones that are not.

- **A frame with no 3D sky or water in view now carries TF2's exposure.** The viewer applied the auto-exposure only on frames that also drew a 3D-sky or water view, so a camera looking at plain indoor or ground geometry was drawn at exposure 1 where TF2 uses 0.70 (the concrete wall 1.53 times, and the whole frame 1.66 times, TF2's brightness). Measured against live TF2 at one far indoor camera: the concrete wall reads 180.4 against TF2's 180.7 (before 276.5), the floor 150.5 against 158.1 (before 228.4), and the whole frame 140.3 against 128.3 (before 212.8). Frames that already drew a 3D sky are unchanged: at the outdoor camera the brick wall reads 440.1 before and after against TF2's 439.3 (docs/RISKS.md, the entry on the world pass getting the exposure; docs/findings/76-the-golden-comparison.md).
  This changes every shot and capture where the camera sees no sky or water, and the auto-exposure the viewer settles to on such frames may move a little, since it is now computed from a frame drawn at the right scale.
  **Not done:** one patch in that frame, white pipes behind a glass-like grating, reads 149.7 against TF2's 228.0 at the same exposure; that is a separate lighting difference the old brightness error had been hiding (docs/RISKS.md, the entry on cp_process_f12's pipes and glass panel).
- **A lamp behind a wall no longer lights a model or takes one of its four light slots.** TF2 casts a ray from the lit point to each light and drops the light when more than 8 units of the way are blocked, for every light kind including spotlights. The viewer did not, so three white spotlights behind `koth_toxic`'s wall lit its vat. The vat's right rim top now reads 16 76 50 against TF2's 14 74 47 (before 62 96 73), matched against a TF2 capture. On `cp_process_f12` the observatory domes now hold no lamp where each held four up-aimed ones behind the roofs; that was not compared against TF2 on screen (docs/RISKS.md, the entry on a lamp behind a wall; docs/findings/66-tf2-barely-uses-dynamic-lights.md).
  This applies to static props, players and other models, and a prop's styled lights; live dynamic lights are not traced, as in TF2.
  **This costs load time:** the lighting built at map load took 3.3 s without the check and 5.6 s with it on `koth_toxic`, about 2.2 s more, as measured in the viewer (a Debug build; docs/measurements/2026-11-02-b666-light-trace-load.md). The pose's lighting column on `cp_process_f12` went from 0.44 to 0.71 ms in single runs while the frame rate itself was too noisy to show it.
  **Partly offset:** the displacement part of the ray cast now sweeps in about a third of the time (over 267,527 rays on `koth_toxic`, 525 to 583 ms down to 156 to 198 ms), by testing each run of eight triangles' box first, a cut in the spirit of TF2's own displacement collision. The profiling probe's cost of the check fell from 0.89 s to 0.64 s as a result, and the output is identical (a checksum over all 13 fields of 267,527 rays is unchanged). **The viewer's load was not re-measured after that change**, so the 2.2 s above is the figure before it; the probe's gain is about 0.3 s, within the noise of the machine it ran on (docs/measurements/2026-11-02-b667-trace-cost.md).
  **Not done:** ropes, the eye light and impact-particle colors use a path that is not traced; whether TF2 traces it is inferred, not read (docs/RISKS.md, the entry on the light computation entry point).
- **A map change that switches HDR on or off resets the water's reflection and refraction targets to black,** as TF2 does when it rebuilds its render targets; a map change that keeps the HDR state keeps them. This matters only after a map with HDR lighting and one without are loaded in the same session. TF2's camera-monitor target is also rebuilt on such a change and the viewer's is not (docs/RISKS.md, the entry on water that samples a target no view wrote).

## Changes in 0.1.0-beta.58

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5390, scene 3477, audio 383, presentation 1334, content 1896, corpus 242, rendering 1470, viewer 163; the UI suite at 84 counted as 76 passed, 8 skipped and 0 failed.
Water figures are on `ctf_2fort` (TF2 and the viewer at the same camera, the mean of a 20 by 20 pixel box, RGB); the `koth_toxic` vat figures are the same kind of box; decal and fog figures are on `cp_process_f12`, `pl_upward_f12` and `ctf_crasher`; the record named under each item holds its figures. Changes matched against a TF2 capture say so, and so do the ones that are not.

- **Water draws only the face toward you.** A water surface is two faces on top of each other, and the one facing down uses the water's "beneath" material. The viewer drew it from above, so 2fort's water looked flat grey-green over TF2's brown.
  At the camera above the water the near surface now reads 42.0 31.3 11.0 against TF2's 41.1 30.6 9.8 (before 61.2 60.6 44.0); the middle of the pond reads 83.3 59.5 30.0 against TF2's 86.6 64.7 38.3 (before 111.5 90.3 60.4); the pillars' submerged parts now show through the surface as they do in TF2 (docs/RISKS.md, the entry on 2fort's water being grey-green; docs/findings/71-the-water-views.md).
  Water has its own back-face culling now, so `TF2VIEW_MODEL_CULL` no longer changes it (with the old shared setting, `TF2VIEW_MODEL_CULL=front` removed 2fort's surface from above entirely). A water material marked `$nocull` keeps both faces; TF2 ships none, so that is untested against the game.
  **Not done:** the middle of the pond is still 4 to 8 levels low in blue, where TF2's surface carries faint bluish highlights; the cause is not found. Seen from below, the picture is unchanged by eye.
- **The screen tint and warp from inside water now draws.** 2fort's `water_warp_2fort` overlay tints and warps the frame while the camera is under the surface; the viewer drew none. At the under-water camera the distant fog now reads 56.0 70.1 66.9 against TF2's 56.9 71.1 67.8 (before 79.7 84.0 66.7), and the near floor 31.2 32.1 28.7 against 33.1 35.1 31.5 (before 46.6 39.9 28.6); the pillars warp as they do in TF2. Cameras above the water are unchanged to the decimal (docs/RISKS.md, the entry on the under-water screen overlay).
  A map change now drops the previous map's overlay textures, so a later map's own overlay of the same name draws its own picture.
  **Not done:** an overlay that is not a Refract material is drawn as nothing or a fade where Valve draws a plain rectangle, and an empty `$underwateroverlay ""` is treated as no overlay where the engine looks up a material with an empty name (docs/RISKS.md, same section).
- **Water on a moving or placed brush (a "brush entity") now draws through the Water shader.** `koth_suijin`, `koth_toxic`, `pd_farmageddon` and `pl_patagonia` carry such water (a census of the 239 installed maps found these four); it drew as the missing-material chequer, magenta and green. On `koth_toxic`'s vat the water now reads 20 88 82 against TF2's 19 86 77 (before, the chequer).
  Water that samples a target no water view has written now reads opaque black, as TF2's target does when it has never been drawn into; that is what brings the vat within a few levels of TF2 (the same camera read 0 1 1 before). TF2 launched with the water views off drew a teal vat too (19 86 77; with the views on it reads 20 86 80).
  **An approximation:** brush water drawn inside a reflection or refraction view samples a snapshot of that view's target taken at its first water draw. The engine samples the target it is drawing into, which Direct3D leaves undefined, so there is no result to match; this is a choice, not parity (docs/RISKS.md, the entry on brush-entity water inside a water view).
  **Checked on screen** only on `koth_toxic`; the other three maps use the same code path and are held by synthetic tests. Whether TF2 itself draws `pd_farmageddon`'s brush water was not verified.
- **Fog colors follow TF2's sRGB decode.** The scene and water fog colors were made linear with a plain power of 2.2; TF2's graphics layer uses the exact sRGB curve. On the `cp_process_f12` frame every changed pixel went darker by 1 to 3 levels and none went lighter; on a fogged outdoor frame of `pl_upward_f12` 35,913 pixels went darker, by up to 5 levels, on the far 3D-sky mountain. That is more than the controller's color predicts (about 1.2); the leading candidate, not checked, is a doubling overlay over the fogged surface (docs/measurements/2026-11-02-fog-colour-curve-plan.md).
  The fog-colored background clears now store the bytes TF2 stores (rather than rounded, clamped values), the clear from inside a water volume is no longer scaled by the exposure, and the water's own tint colors take the engine's table (docs/measurements/2026-11-02-fog-open-items-plan.md). The `r_shader_srgb` setting is honored for the height-fog color only, and at its default of 0 the picture is the same; the rest of what `r_shader_srgb 1` changes in TF2 (how it encodes its output) is not modeled. **Not compared against a TF2 capture on screen:** these figures are the viewer before and after.
- **Scorch marks, bullet holes and other modulating materials now match TF2's arithmetic, including in fog.**
  A plain `Modulate` material drew about twice too bright because the viewer lit it and TF2 does not: a texel of 128 over a surface of 188 drew 129 and now draws about 94 (TF2's arithmetic gives 94). A modulating material now multiplies the stored colors exactly as TF2's blend does.
  On `ctf_crasher`'s scorch with fog off, the grey surround is 1.000 against TF2's 1.000 (before 0.87), and against TF2 the ring is 0.704 against 0.725 (0.690 before the exact blend) and the centre 0.577 against 0.591 (0.554 before). The surround's fully transparent pixels are no longer drawn at all.
  Modulating materials now fog toward TF2's grey: with fog on, the scorch's ring is multiplied by 1.065 (TF2 1.065) and its centre by 1.123 (TF2 1.116). This also changes `mp_energy` on `koth_nucleus` and `arena_nucleus`, which were at full strength in fog (docs/findings/18-decals.md, docs/measurements/2026-11-02-modulate-fog-plan.md).
  **Not done:** the scorch's interior is still 2 to 3% darker than TF2's and the cause is not found.
- **Decals on models are lit by the model's light.** A bullet hole on a wooden prop was drawn at full brightness; TF2 lights it with the prop's own light, so in the dark it was a pale spot. On `cp_process_f12` (tick 40,000, three cameras, only pixels that moved by more than 3 levels) every moved pixel went darker: the hole on the dark crate stack went from a mean of 72.5 to 49.2 (39 pixels), the second camera from 54.1 to 36.5 (68 pixels), and two holes on a shelf in a lit room from 139.5 to 134.9 (38 pixels). **Not compared against real TF2 on screen** (docs/RISKS.md, the entry on a static prop's studio decal).
  **This costs load time:** the light is built when the map loads, as TF2 does, an estimated 0.85 seconds longer on the f12 demo (an estimate from the number of states built and the cost of each, not a before and after run; same entry). It adds nothing while playing.
- **A spotlight whose cone misses a model no longer takes one of the model's four light slots.** Lights are now ranked by distance times the spot cone, as TF2's light cache does, so a spot aimed away from the model scores zero. On `koth_toxic`'s vat the walls were grey where TF2's are green; now the inner rim wall reads 17 61 41 against TF2's 16 60 41 (before 13 18 16), and the outer wall 13 56 39 against 15 56 38 (before 7 13 9). This applies to players, dynamic models, static props and decals.
  A spot that misses the model's lighting point but covers part of the model now lights none of it, which is what TF2 does if its ranking multiplies the cone, a step read in pieces and not as one instruction.
  **Not done:** the vat's rim top is still lighter than TF2's (32 83 60 against 13 76 52 at one camera), and its right rim top is lighter still (see *Known gaps*).
- **Animation layer order matches Valve's.** Fading sequences are blended newest first, and every layered sequence runs its local pass. No frame with two fading sequences was captured: three before/after shots at ticks where a transition was in flight differed by 0 pixels, so this is held by tests that read exact values (docs/measurements/2026-11-01-layer-order-plan.md). The local-layer part reaches only the first-person arms (all 48 such sequences in the game files are arm animations), and only while one fades out.
- **IK-lock work is a little faster.** The accumulate part of a pose rebuild is about 0.011 ms lower per rebuild (12% of that part), and the layered path allocates nothing. The total per rebuild is not distinguished from noise at this resolution, so call it a small gain (docs/measurements/2026-11-02-iklock-compose-cost.md). The output is bit-identical in the differential tests.

## Changes in 0.1.0-beta.57

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5378, scene 3424,
audio 383, presentation 1330, content 1890, corpus 242, rendering 1340, viewer 159, UI suite 84 of 84 counted as 76 passed + 8 skipped + 0 failed; CI on the merge commit 105e5584 green with 2 annotations, both the notice that the runner label `ubuntu-latest` moves to Ubuntu 26 (no warnings, no errors; Test run 41244338821, CodeQL run 41244338780). One UI-suite test, the speed slider's end keys, failed once in a full run at commit 0979f203 and passed in the full runs since, including this release's gate (B632).
Figures are on the `cp_process_f12` recording, one machine, first person unless it says otherwise; the file beside each
figure holds it. Several changes below are parity fixes that cost frames, and are reported as costs.

- **Scorch marks and other modulating decals are no longer darkened by the exposure (B635).** Close to an explosion on
  `cp_process_f12` the floor around a scorch drew as dark, blocky, straight-edged squares: the HDR exposure was applied to
  a decal that Valve draws with no exposure, so the scorch's neutral grey surround darkened the whole 166-unit square
  whenever the exposure sat below one (docs/findings/18-decals.md, docs/measurements/2026-10-31-explosive-decals-vs-tf2.md).
  At tick 30400 the fixed build differs from the old one in 210,577 of 542,184 pixels, and the difference image is the decal squares and nothing else (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md).
  **Not compared against real TF2 on screen:** a frame of TF2 at the same camera was not captured, because the roaming camera's pitch cannot be set from the console in demo playback (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md).
  Only frames that draw a 3D-sky or water view carried the exposure into the world, so a far camera drew the old and the new build identically (0 pixels) and a close one very differently (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md; the cause is open, B636 under *Known gaps*).
- **A Modulate material on world brushwork now multiplies instead of drawing opaque, and five shipped `$additive` Modulate
  materials multiply as Valve's shader does (B635).** A Modulate brush drew its own texel opaque (176 over a 188 surface) and now multiplies (docs/findings/18-decals.md).
  The five are `effects/red`, `effects/combine_binocoverlay`, `models/props_nucleus/mp_energy`, `models/vgui/filmscreen_dark` and `models/effects/comball_glow1`; they were drawn added and fogged to black
  (docs/findings/18-decals.md). **`mp_energy` on `arena_nucleus` and `koth_nucleus` changes look and now gets no fog (B637)** (docs/RISKS.md, B637).
  Held by synthetic render tests, not by a capture of those maps (docs/findings/18-decals.md).
  **Not done:** a plain Modulate draws about twice too bright (B638), a modulating draw takes no fog (B637), a decal is not alpha-tested (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md); see *Known gaps*.
- **Gestures, reloads and transitions accumulate their own layered sequences, each with its own IK-lock bracket, as Valve's
  `AccumulatePose` does (B624, B625, B626).** A gesture's or a fading transition's layered animation was never played; now it is (docs/RISKS.md, B624; plan: docs/measurements/2026-10-31-sequence-autolayers-plan.md).
  Measured as pixels on f12, camera held: a soldier mid rocket-jump playing `ReloadStand_PRIMARY_loop` (tick 30000) changes in 19,894 of 542,184 pixels
  (before, the launcher hangs from one hand; after, both arms hold it raised), and the voice gesture `gesture_primary_help` (tick 29900) in 4,088 pixels
  (the left hand goes up to his head); a repeat of the same build differs in 0 (docs/RISKS.md, B624; the HUD band is excluded from both counts).
  **Not compared against real TF2 on screen:** this is what Valve's structure produces, and whether it matches the game is the owner's call (docs/RISKS.md, B624).
  **This costs frames:** roots total 0.488 to 0.530 ms per root rebuild, +0.042 (+9%), with 12.9 to 15.9 samples a rebuild; a parity cost, not a regression to chase (docs/measurements/2026-10-31-b624-cost.md).
  Against the start of the day's work the roots total is still about 0.08 ms lower (0.608 to 0.530) (docs/measurements/2026-10-31-b624-cost.md).
  **Not done:** the transition order (B633), local layers inside nested sequences (B634), autoplay IK rules in their own context (B631); see *Known gaps*.
- **A failed IK lock solve still pins the foot (B622).** Valve slams the captured rotation onto the foot even when the solve fails; ours skipped it (docs/RISKS.md, B622).
  No visible change was measured: the one failing solve located on f12 (tick 58301, 3 failures in 2,794 solves) came from a hitbox query for a bullet decal, never from a drawn pose, and no scene pixel moved in the two shots taken for B624 (docs/RISKS.md, B622, B624).
- **Face flex is cheaper.** `flex` per rebuild fell from 0.607 to 0.463 ms, the means of three runs against three (-0.144 ms, 24%); the ranges are 0.565-0.675 before and 0.424-0.537 after, apart (docs/measurements/2026-10-30-flex-for-cost-after.md).
  Two of the six runs (one before, one after) were taken while the machine was slower, so adjacent pairs differ by 0.028 to 0.251 and the pairs are noisier than the means; the three earlier before runs read 0.527-0.546 (docs/measurements/2026-10-30-flex-for-cost-after.md, docs/measurements/2026-10-30-flex-for-cost.md).
  The output is bit-identical in the byte test (195 frames, three models) and 0 pixels differ at a talking scout's face, with a deliberately changed build differing in 1,877 (docs/measurements/2026-10-30-flex-for-cost-after.md).
  `camera` and the frame mean are not claimed: their ranges overlap (docs/measurements/2026-10-30-flex-for-cost-after.md).
  **Not done:** about 9 ns for each vertex animation applied remains, and where it goes is not resolved (docs/measurements/2026-10-30-flex-for-cost-after.md).
- **Bone setup decodes each pair of keyframes in one pass.** Base plus layer sampling fell from 0.360 to 0.274 ms per root rebuild in the second set of three runs (docs/measurements/2026-10-31-frame-pair-one-pass.md).
  **The first set of three carried load noise** (0.360 to 0.318, roots total -0.020, inside the run spread of about 0.1 ms); the second spread only 0.012 ms across its runs, and the safe statement is sampling down by 0.06-0.09 ms per root rebuild (docs/measurements/2026-10-31-frame-pair-one-pass.md).
  The pose is kept dense through accumulate: the roots total did not move measurably (0.495 before; 0.475 and 0.492 in two sets), base plus layer sampling is about 0.01 ms lower, and `adjust` fell from 0.0043 to 0.0020 ms (docs/measurements/2026-10-31-dense-pose.md).
  The output is bit-identical in the differential tests: 711,568 + 102,516 real-model samples for the frame pair, 188,256 real grid blends and 504 real builds for the dense pose (docs/measurements/2026-10-31-frame-pair-one-pass.md, docs/measurements/2026-10-31-dense-pose.md).
- **New viewer development control `TF2VIEW_MODEL_VERTS`.** `"3"` caps the vertices each model draw submits (0 skips the draw), keeping every bind and state change, to split a pass's GPU time into vertex work and per-draw cost; it changes the picture, and a cap that is not a multiple of 3 draws partial triangles, so use 3 or 0 (`tf2demoview --help`; docs/RISKS.md, B597).
- **Measurement note: per-pass GPU figures depend on whether any part of the window is visible.** Clear, Sky3D and World GPU time are comparable only within one visibility state; the frame mean, render thread, `camera`, `advance` and `hud` do not move with it: 6.73 ms in one state against 6.69 ms in the other, ranges overlapping (docs/measurements/2026-10-30-gpu-state-selector.md).
  Run per-pass GPU measurements with the window off screen (`TF2VIEW_WINDOW_POS=-3000,100`) (docs/measurements/2026-10-30-gpu-state-selector.md).

## Changes in 0.1.0-beta.56

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5352, scene 3401,
audio 383, presentation 1327, content 1861, corpus 242, rendering 1275, viewer 159, UI suite 84 of 84 with 0 skipped; CI on the merge commit efd5d496 green with 2 annotations, both the notice that the runner label `ubuntu-latest` moves to Ubuntu 26 (no warnings, no errors; Test run 41055706448, CodeQL run 41055706449).
Figures are on the `cp_process_f12` recording, one machine, first person unless it says otherwise; the file beside each
figure holds it.

- **The pose is built beside the frame in flight, and the main thread no longer waits for it (rung 3, D239).**
  `camera wait` in the steady first-person window fell from 0.491-0.509 ms to 0.000-0.002 ms (docs/measurements/2026-10-28-double-buffer-pose.md).
  The steady first-person frame on f12 fell by 0.49 ms, 7.2%; over the whole 20 s window by 0.62 ms (docs/measurements/2026-10-28-double-buffer-pose.md).
  The world was identical in both views (docs/measurements/2026-10-28-double-buffer-pose.md).
  On the empty view `camera wait` reads 0.000-0.003 ms in both builds, so nothing was left to remove there (docs/measurements/2026-10-28-double-buffer-pose.md).
  **Not done:** the wait still sits after the pose rather than at the hand-off, and it measures 0.00 ms on f12, so moving it
  buys nothing there (docs/measurements/2026-10-28-double-buffer-pose.md).
  One UI-suite test hung once in the merge gate; it is filed as a known flake (B609) and did not reproduce in 6 clean
  baseline suites or 6 suites of the branch (docs/measurements/2026-10-28-double-buffer-pose.md).
- **The sample walks the live entities, and the undrawable tally counts by object (B259).** The sample's closing walk
  covered all 6,456 tracks of f12 for about 492 live props; it now walks a maintained list of the tracks that answer, in
  track order (docs/measurements/2026-10-28-b259-entity-walks.md).
  Sample walk: -0.115 to -0.125 ms on `sample`; `advance` -0.141 ms on the empty view and -0.169 ms in first person,
  ranges apart (docs/measurements/2026-10-28-b259-entity-walks.md).
  The undrawable tally's string work: -0.065 to -0.070 ms on `collate` (the probe read 0.065 ms to 0.010 ms) (docs/measurements/2026-10-28-b259-entity-walks.md).
  Together 0.185 ms a frame in the empty view (6.1% of 3.02 ms) and 0.19 ms in first person (2.7% of 7.06 ms); these are
  sums of the moment-line differences (docs/measurements/2026-10-28-b259-entity-walks.md).
  **The frame time itself is not claimed:** its ranges overlap (docs/measurements/2026-10-28-b259-entity-walks.md).
  Every paused frame compared showed the same world, the queued-render verifier saw 0 changed frames, and the instance
  hashes agree between builds as closely as between runs of one build (docs/measurements/2026-10-28-b259-entity-walks.md).
  **These figures were timed on the first implementation, before the review rounds changed it** (a per-track ordinal map,
  a refusal of a track listed twice, and changes to how the tally keys its cache); the timing was not repeated afterwards,
  and the review-round code is checked by tests and the gate, not by a new timing (docs/measurements/2026-10-28-b259-entity-walks.md).
  Behaviour change: a recording whose track list names the same track twice now fails to build instead of drawing it
  twice; the gate's committed recordings never do, which was checked on those recordings only, not on every recording
  you may own (docs/RISKS.md, B259, 'Filed at the merge').
- **Less garbage per frame (B599).** Four allocation sites were removed, each its own change and each timed ABBA+BAAB in
  both views, with the world pixels matching and the queued-render verifier reporting 0 changed frames (docs/RISKS.md, B599).
  Measured as a chain of the four steps (not one paired run): first-person main-thread allocation 750,856 to 448,810 bytes
  a frame, about -40%; GC pause 0.22-0.23 ms to 0.15-0.17 ms a frame (docs/RISKS.md, B599, 'Chained, not paired' paragraph).
  Per item, first person / empty view main-thread bytes a frame: econ attribute walk -105 KB (-14%) / -11 KB (-2.8%),
  `camera pose` -0.101 ms (1.7%) and the frame -0.095 ms with ranges apart by only 0.005 ms, so marginal (docs/measurements/2026-10-29-econ-attribute-walk.md);
  impact batches -121 KB (-18.7%) / -79 KB (-20.6%), `camera particles` -0.057 ms, frame not claimed (docs/measurements/2026-10-29-impact-batches.md);
  effect entities -43 KB (-8.1%) / -41 KB (-13.5%), `camera particles` -0.025 ms, frame not claimed (docs/measurements/2026-10-29-effect-entity-callbacks.md);
  attachments -33 KB (-6.8%) / -32 KB (-12.2%), nothing claimed on time (docs/measurements/2026-10-29-attachment-matrices.md).
  The census that ranked the sites is docs/measurements/2026-10-29-allocation-census.md.
  **A frame-time gain is claimed only for the attribute walk, and only marginally;** the others are kept for the bytes
  they save (docs/measurements/2026-10-29-econ-attribute-walk.md).
  The attribute walk gives exactly the old result for all 6,750 shapes tested (15 list shapes for each of the three lists, under both item-id answers, 15 × 15 × 15 × 2; a test compares each with the old algorithm: tests/Tf2DemoSalvage.Core.Tests/Scene/EconAttributeResolutionTests.cs).
- **Exporting and compiling a demo keeps a game event's text bytes exactly (`-a`, `-c`).** Old clients sent a name change
  with a space between every byte, which is not valid UTF-8; the reader turned each stray byte into a replacement
  character, so rebuilding the demo wrote a different event (386 bits became 610, and 378 became 602 for the later rename)
  (docs/findings/02-net-messages.md).
  Over every writable message of the 24 committed demos (441,637 messages) the only mismatches were four
  `player_changename` events, two each in the 2010 (build 4231) and 2011 (build 4604) scripted recordings; after the fix
  none differ (docs/findings/02-net-messages.md).
  The event is written back as the bytes it was read from (docs/findings/02-net-messages.md).
  **Not done:** the `-a` text form still prints that one event as a declined raw record (RISKS B611), so it cannot be
  edited as text; the bytes survive (docs/findings/02-net-messages.md).

## Changes in 0.1.0-beta.55

Gate for this release (every test executed, 0 failed): core 2713, cli 75, logging 37, fonts 5, animation 5352, scene 3379,
audio 383, presentation 1323, content 1859, corpus 236, rendering 1270, viewer 159, UI suite 84 of 84 with 0 skipped; CI on
the merge commit cb7dbb21 green with 0 annotations (Test run 40663194687, CodeQL run 40663194672). Figures are on the
`cp_process_f12` recording, one machine, first person unless it says otherwise; the file beside each figure holds it.

- **New setting: `demo_retimeview`, default 1. Point-of-view demos recorded over a jittery connection get a smoother
  first-person camera (D238).** TF2 stamps each packet of a point-of-view demo with the time the recording client received it, and
  the camera positions are spread along those stamps, so a connection that delivers two packets in one tick and none in the
  next shows as uneven camera speed. The server's own tick is in every packet. With the setting on, the camera's **position**
  is spread along the server's tick; the view angles stay on the stamps, as TF2 plays them. `demo_retimeview 0` gives TF2's
  exact camera. To turn it off, put `demo_retimeview 0` in `settings.cfg`, or for one run use `tf2demoview <demo> +demo_retimeview 0`.
  On a stuttering demo a user reported (a pl_pier match, 23 players): camera-position pacing unevenness (CV of speed) 0.877 to 0.246, and
  frames more than 50% off their neighbors 20.7% to 3.2% (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  The same packet rate without any jitter reads 0.111, so what is left is partly the player's own motion (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  A calm 2013 recording: 3.3% to 1.2% of frames. A modern loaded match (`rgl-pug-2026-08-10-pov`): 30.7% to 21.3%
  (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  Where the server itself lost time, the camera holds for a frame. A teleport (a respawn) that falls across a stamp gap is held, as
  TF2's own teleport rule holds it, instead of being smeared over several frames (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  A demo whose packets carry no server tick, or whose stamps and ticks disagree by more than 8 ticks, plays as TF2 plays it.
  A SourceTV demo is unchanged by the setting: it records no view, and the one specimen checked answered nothing at all 23,899 of its ticks, on or off (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  No frame-time figure is claimed; nothing there is a time (docs/measurements/2026-10-27-retime-view-by-server-tick.md). The costs are under *Known gaps*.
- **Opening a map takes about half a second longer, and no static prop's lighting is built while the demo plays (B607).**
  The viewer now builds every static prop's lighting when the map loads, as TF2 does, instead of when each prop first comes
  into view. Before play on f12: +0.5-0.6 s (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  In a 20 s run of play: 233 colour-mesh builds (10.8-17.3 ms) to 0, and static-state builds to 0 (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  Those builds were a stall as each prop came into view, not a per-frame cost (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  **Frame time is unchanged:** 8.37-8.38 ms against 8.35-8.39 ms (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  The screenshot matches outside the frame-rate readout (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  The load-time figures predate two counter fixes, so only the total, +0.5-0.6 s, is supported (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  **These figures were timed on the first implementation, before four review rounds changed it** (a cached ranking for
  bump-mapped props, read-only views of the cached lists, a dropped rebuild); the timing was not repeated afterwards, and f12 draws
  no bump-mapped prop that would exercise the cached ranking (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
- **Static props no longer check every dynamic-light slot (parity).** The viewer read all 32 dynamic-light slots for every
  static prop every frame; TF2 reads only the lights that are live.
  Static-prop lighting (`baked`): 0.450-0.488 ms to 0.050-0.075 ms a frame, -0.40 to -0.44 ms (docs/measurements/2026-10-27-static-prop-lighting.md).
  Frame: **-0.37 to -0.47 ms, 4.4-5.5%** (docs/measurements/2026-10-27-static-prop-lighting.md).
  The screenshot matches outside the frame-rate readout (docs/measurements/2026-10-27-static-prop-lighting.md).
  **Not exercised by these runs:** f12 had no live dynamic light and no styled light at any drawn static prop in the window, so
  the dynamic-light path is checked by tests, not by this timing (docs/measurements/2026-10-27-static-prop-lighting.md).
  Empty view: no change, because no prop is visited there (docs/measurements/2026-10-27-static-prop-lighting.md).
- **The HUD's font check takes constant time (B608, parity).** Each character of HUD text used to search a list of font
  handles; TF2 checks a bound.
  On an empty view, `hud` 0.61-0.81 ms to 0.25-0.30 ms, -0.41 ms; the chat panel 0.29-0.39 ms to 0.011 ms (docs/measurements/2026-10-27-empty-view-breakdown.md).
  **The frame time is not claimed to have fallen:** the ranges overlap, and other passes read higher in the after build (docs/measurements/2026-10-27-empty-view-breakdown.md).
  Steady window 3.81 to 3.35 ms; 3.45 to 3.35 ms with one outlying run left out (docs/measurements/2026-10-27-empty-view-breakdown.md).
  First person is one run per build: `hud` fell 0.31 ms, with no spread, supporting only (docs/measurements/2026-10-27-empty-view-breakdown.md).
  The screenshots match outside the frame-time overlay, but the chat had faded in both, so they cannot speak for the chat's
  own text, and the world was not compared (docs/measurements/2026-10-27-empty-view-breakdown.md).
- **The world is walked only through the parts the visibility set reaches, as TF2 does (B259).** The listed leaves and
  surfaces are unchanged on `cp_process` and `cp_badlands` (docs/measurements/2026-10-28-pvs-node-prune.md).
  Camera setup in first person: 0.761-0.770 ms to 0.404-0.415 ms, **-0.36 ms, 5.3% of the frame** (docs/measurements/2026-10-28-pvs-node-prune.md).
  The sky view's share: 0.198 ms to 0.050-0.052 ms (docs/measurements/2026-10-28-pvs-node-prune.md).
  **Most of that saving became waiting.** The main thread now finishes sooner and waits longer for the render thread to finish
  the previous frame (`camera wait` 0.253-0.263 ms to 0.554-0.568 ms); the render thread's own time did not change (docs/measurements/2026-10-28-pvs-node-prune.md).
  Frame in the steady window: **-0.12 ms**, ranges apart, and only with one disturbed run left out (docs/measurements/2026-10-28-pvs-node-prune.md).
  Over the whole 20 s the ranges overlap and there is no difference (docs/measurements/2026-10-28-pvs-node-prune.md).
  Empty view: no change claimed (docs/measurements/2026-10-28-pvs-node-prune.md).
  The screenshots match in the world at one paused tick with two cameras; nothing on a moving path was compared (docs/measurements/2026-10-28-pvs-node-prune.md).

## Changes in 0.1.0-beta.54

Gate for this release (every test executed, 0 failed): core 2680, cli 75, logging 37, fonts 5, animation 5352, scene 3360,
audio 383, presentation 1321, content 1859, corpus 235, rendering 1252, viewer 159, UI suite 84 of 84 with 0 skipped; CI on
the merge commit green with 0 annotations. Figures are on the `cp_process_f12` recording, one machine, first person unless it says
otherwise; the file beside each figure holds it.

- **Attachment queries no longer rebuild a skeleton the same frame already built (parity).** The viewer advanced its bone
  clock once per drawing pass; TF2 advances it once a frame, so every query made after a pass saw a stale clock and rebuilt.
  Attachment builds: 7.4-7.5 to 3.5 a frame (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  The burst search that makes the queries: 0.55-0.56 to 0.32-0.33 ms a frame (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  Frame: **-0.43 to -0.53 ms, 4.7-5.8%** (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  From tick 30031 on, the bones drawn equal the old build's on every label compared; the first ~30 ticks are outside what
  that comparison can judge (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
- **Detail sprites (grass) are sorted per leaf, as TF2 sorts them.** Gummo, first person, in detail range:
  detail cost 0.729-0.753 ms to 0.454-0.459 ms a frame, **-0.27 to -0.30 ms** (docs/measurements/2026-10-27-detail-transport-b577.md).
  Frame 8.93-9.27 ms to 8.71-8.83 ms, ranges apart (docs/measurements/2026-10-27-detail-transport-b577.md).
  The sort is Valve's own heap sort, which is not stable, so sprites at exactly equal distance can swap places with
  the previous version (docs/measurements/2026-10-27-detail-transport-b577.md).
- **New setting: `cl_threaded_bone_setup`, default 0, as in TF2.** At 1 the skeletons the previous frame used are posed
  on the worker threads before the frame. With it on the pose equals the off pose on every label compared (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  `setup` falls 0.13-0.17 ms (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  **The frame time did not separate:** 8.64-8.72 ms off, 8.53-8.68 ms on (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  It stays off.
- **No measured change:** the playback bar's tick label is skipped when it has not changed, and a one-shot particle effect
  that finished is served from a cache. Neither moved the frame (docs/measurements/2026-10-27-detail-transport-b577.md).
  They stay as parity and allocation tidying. The cost in particle dispatch is in the live effects' offers, not the finished
  ones, and is not yet split out (docs/measurements/2026-10-27-detail-transport-b577.md).

## Changes in 0.1.0-beta.53

Released 2026-10-27.

Gate for this release (every test executed, 0 failed): core 2680, cli 75, logging 37, fonts 5, animation 5346, scene 3346,
audio 383, presentation 1306, content 1859, corpus 235, rendering 1252, viewer 157, UI suite 84 of 84 with 0 skipped; CI on
the release commit green with 0 annotations. Figures are on the `cp_process_f12` recording, one machine, first person unless it says
otherwise; the file beside each figure holds it.

- **The sun costs almost nothing now (B594).** A sky trace used to test every piece of terrain along its whole 57,016-unit
  length, though the walls had already stopped it. It now stops where the walls stop it, with the same answers.
  Sun: 0.457-0.465 ms to 0.012-0.013 ms a frame, with the same 1.52-1.55 calls a frame (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  Frame: 9.37-9.55 ms to 8.74-8.94 ms, **-0.6 ms, -6.5%** (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  The sun is 0.45 ms of that; the rest is *estimated*, not timed, to be other traces that take the same limit (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  Empty view: frame 3.60-3.63 ms to 3.53-3.55 ms, -0.06 ms (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  On the real map, 0 of 50,000 traces differ from the old answer (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
- **Particle effects are stepped on several threads, as TF2 does (`r_threaded_particles`, default 1).** The picture is the
  same. The step splits across your physical cores minus one, and effects with 4 steps or fewer stay on one thread.
  Particle step (`bursts/step`): 0.275-0.282 ms to 0.196-0.204 ms a frame, -0.07 to -0.09 ms (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  **The whole-frame gain is not established:** frame 8.93-9.03 ms to 8.74-8.94 ms, and the two ranges touch (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  To go back to one thread, put `r_threaded_particles 0` in `settings.cfg`, or use `+r_threaded_particles 0` for one run
  (`tf2demoview --help`). Thresholds of 0 and 16 gave the same step as 4, so 4 is kept without a measured advantage (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
- **A face uploads only the part of its stream that can move (B597).** Each model sends its first-to-last animated
  slots instead of the whole stream. The picture is the same (tests compare every pixel).
  Upload: 3.155-3.159 MB to 1.261-1.265 MB a frame (docs/measurements/2026-10-26-b597-flex-range.md).
  Flex span: 0.296-0.305 ms to 0.149-0.156 ms a frame (docs/measurements/2026-10-26-b597-flex-range.md).
  **Frame time did not separate:** 10.04-10.17 ms before, 9.99-10.31 ms after (docs/measurements/2026-10-26-b597-flex-range.md).
  A cache that skipped a face whose animation had not changed was tried and removed: under 1% of faces held still (docs/measurements/2026-10-26-b597-face-cache.md).
- **Occlusion tests are uploaded once a frame.** Occlusion pass: 0.372-0.377 ms to 0.174-0.192 ms, -0.18 to -0.20 ms (docs/measurements/2026-10-26-b597-constant-ring-and-occlusion.md).
  That file attributes no frame-time change to it. A second change tried beside it, constant rings, measured slightly
  slower and was removed (D235).
- **Less garbage per frame.** Three allocation sites removed. Gummo first person: 1.15-1.19 MB to 0.84-0.90 MB a frame,
  -0.30 MB, -26%; GC pause 0.20-0.23 ms to 0.15-0.18 ms a frame (docs/measurements/2026-10-25-b599-three-allocation-sites.md).
  Frame time did not separate (docs/measurements/2026-10-25-b599-three-allocation-sites.md).
- **Weapon scripts and face-sound lengths are read before play, not during it.** Main-thread file reads in play: 36 to 0
  in each of five runs; loading takes 51.5-65.9 ms for the face lengths (docs/measurements/2026-10-25-b595-part6-main-thread-reads-in-play.md).
  The mean frame time did not move beyond run-to-run spread, and the weapon scripts' load cost was **not measured** (docs/measurements/2026-10-25-b595-part6-main-thread-reads-in-play.md).
- **Player animation variants are picked the way TF2 picks them.** Where a class model has several sequences for one
  activity, the viewer now chooses at random by their weights when the player enters the activity and holds that choice
  until the activity changes, instead of always showing the heaviest. Gestures (flinches, reloads, voice commands) pick
  their variant once when they start, the same way. Picks are reproducible: seeking to a moment shows the variant that
  playing through to it showed, with three exceptions — a player who had been in that activity for more than 2048 ticks
  (31 seconds on a 66-tick server), a change too brief for playback at your frame rate to see, and a point-of-view
  demo's recorder, whose movement is read differently while seeking.
- **The cost.** About 140 KB of memory, no per-frame allocation while playing (docs/measurements/2026-10-25-d233-activity-tuples-cost.md).
- **A seek** spends about 9 ms (up to 57 ms) recovering 10 players' variants on the f12 demo, an estimated 22 ms for 24 (docs/measurements/2026-10-25-d233-activity-tuples-cost.md).
- **Four more things now follow the game, each held by tests and none seen on screen yet** (finding 97):
  - A **zoomed recorder and his gear are no longer drawn** in any view, including a monitor (B598). A decal can still
    land on him. A player you follow stays visible in a monitor. **Not checked:** a point-of-view demo where the
    recorder scopes, seen in third person.
  - **Detail props (grass) reach out to the plain `cl_detaildist`,** and the zoom's field-of-view factor now reaches the
    detail fade (B580). Not re-run on f12.
  - **A camera monitor lights the followed player through the light cache,** as the game does (B594). No screenshot taken.
  - **A sequence of zero or negative weight** is treated as the engine treats it when choosing (B584).
- **A running point-of-view recorder is no longer predicted to stand still so often (B604).** Collision with walls and
  slopes now uses Source's published clip, so a player resting against a wall is not stopped dead by it.
  Gaps where prediction says still while the server says over 100 u/s: 7,723 to 2,369 on etf2l-12025 (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The same on `rgl-pug-2026-08-10-pov`, a match whose map matches: 3,194 to 1,000 of 94,321 gaps (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The footstep ground probe also treats a player clip as ground (tests only). The remainder is open (see *Known gaps*).
- **Rewinding a point-of-view demo re-reads far less.** On etf2l-12025, mean 6.978 ms to 0.026 ms (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  Commands re-read a rewind: 57,714.9 to 40.9 (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  This holds only for a file the viewer can show has a simple shape (D234). Any other file is re-read from its start, up to 44.778 ms on that demo (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  Of 75 demos swept, all 75 were simple; the other 708 of 783 had not been swept when this was written (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The 0.026 ms run did not check that the desktop was quiet (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).

## Changes in 0.1.0-beta.52

Released 2026-10-25.

- **The HUD's texture sheets are now loaded when the HUD starts, as in TF2,** not at the first kill drawn with each one.
  Before, the main thread read each sheet from disk in the middle of play. In one cold-disk run that read cost 361.1 ms and 223.9 ms inside two stalls (`docs/measurements/2026-10-25-b595-sync-io-in-hud-and-pose.md`).
  Warm disk, `cp_process_f12`: main-thread file reads in play went from 45 to 33 over 20 s, none of them a HUD sheet (`docs/measurements/2026-10-25-b595-sync-io-in-hud-and-pose.md`).
  **Not shown yet:** a cold-disk run after the change. The reads moved out of play; a stall disappearing was not observed, so treat the cold-disk benefit as expected, not measured.
- **The first-person view builds its draw list faster.** A set of props was compared member by member; it now compares by reference. What is drawn does not change.
  `cp_process_f12`, first person, `drawlist` per frame: 0.56 and 0.46 ms before, 0.22 and 0.21 ms after (`docs/measurements/2026-10-24-drawlist-parts.md`).
  The filter part: 0.30-0.35 ms before, 0.06 ms after (`docs/measurements/2026-10-24-drawlist-parts.md`). This was in beta.51 and was left out of its notes.

## Changes in 0.1.0-beta.51

Released 2026-10-25.

- **The viewer's log file is now written in the background (D230).** Writing it used to pause playback for up to about a
  tenth of a second now and then (`docs/measurements/2026-10-24-d230-async-file-log.md`). A log on disk lags by a fraction of a second while the viewer runs, and it is complete
  after a normal close or a crash the viewer can report. Ending a frozen viewer with Task Manager still leaves its log current up to the freeze
  (see *Known gaps*).
  Main-thread time spent writing the log, per 60 s run on `cp_process_f12`: 5.6-691.1 ms before, 0.0 ms after (`docs/measurements/2026-10-24-d230-async-file-log.md`).
  **This removes the log's share of the hitches, not all of them.** Frames over 100 ms across five 60 s runs: 7 before, 4 after, all four in one run, as `hud` and `pose` stalls that show no log time (`docs/measurements/2026-10-24-d230-async-file-log.md`).
  Their cause is not yet explained; one candidate, `hud` texture reads, is addressed in beta.52 but not shown to be the cause.
- **Two repeated log lines are quieter.** The viewmodel skin line is written once per skin change, and the muzzle-flash
  line is written only at Debug level. Each used to be flushed to disk from the frame (`docs/measurements/2026-10-24-b595-first-use-builds.md`,
  `docs/measurements/2026-10-24-muzzle-flash-log-line.md`). What is drawn does not change.

## Changes in 0.1.0-beta.50

Released 2026-10-24.

- **Detail props (grass and small sprites) cost almost nothing to place.** Like TF2, the viewer now reaches only the
  detail props in the leaves near the camera instead of every prop in the map. The drawn detail is unchanged.
  On `cp_process_f12`, first person: detail step 0.55 ms to 0.002 ms a frame (measurements/2026-10-23-b580-detail-reach.md).
  Whole frame about 13.1 ms to about 12.3 ms (measurements/2026-10-23-b580-detail-reach.md).
- **The HUD event feed no longer walks the whole match every frame.** What the HUD shows is unchanged.
  Empty view: its stage 0.13-0.20 ms to 0-0.02 ms a frame (measurements/2026-10-23-hud-event-feed-window.md).
- **The viewer now draws on a second thread by default**, as TF2 does. `mat_queue_mode` defaults to TF2's own `-1`:
  on a machine with two or more physical CPU cores each frame is drawn on a second thread, and on one core it is drawn
  on the main thread as before. On the author's `cp_process_f12` recording this was measured at about 14% faster.
  Frame time: 13.04 ms to 11.25 ms (finding 98, measurements/2026-10-23-queued-render-thread-rung-2.md).
  To get the old behaviour back, set `mat_queue_mode 0` in `settings.cfg`, or use `+mat_queue_mode 0` for one run.
  A `settings.cfg` saved by an earlier version keeps following the default, because the viewer writes defaults as
  comments.

## Changes in 0.1.0-beta.49

Released 2026-10-23.

- **New setting: `mat_queue_mode`.** Set it to 2 to draw each frame on a second thread, as TF2 does with its own setting
  of that name. It is off by default, so the viewer behaves as before. It was measured on the author's `cp_process_f12`
  recording, in first person at 1280x720, over repeated alternating runs on a quiet machine.
  Frame time: 13.04 ms to 11.25 ms, 76.7 to 88.9 fps, about 14% faster (finding 98, measurements/2026-10-23-queued-render-thread-rung-2.md).
  TF2 turns this on by itself when the machine has two or more physical CPU cores; the viewer does not yet, and a later
  release may make it the default after more testing.
- **Screenshots, `--shot` and seeking wait for the second thread** to finish its frame before they read anything.
- **Mirrors and monitors show their own camera's view.** On maps such as Boardwalk they used to draw the main view's
  geometry, so the room behind the player showed as black (finding 98).
- **Alt+Enter no longer starts DXGI's own full screen switch**, which could hang the viewer in the threaded mode. Full
  screen still works through the viewer's own control.
- **Developer note.** `--measure` prints two new parts, `camera wait` and `queue render thread`.

## Changes in 0.1.0-beta.48

Released 2026-10-22.

- **A sound no longer freezes a frame the first time it plays.** A sound that was not loaded yet used to be read from
  the game files and decoded in the middle of a frame. It now loads in the background and starts as soon as it is
  ready, which is how TF2 treats a sound whose data has not arrived. On the author's `cp_process_f12` recording, over
  60 seconds of playback, sounds read or decoded on the render thread went from 5 to 0 (finding 90).
  The one hitch the game's own log flagged, a 171 ms stall on a voice line, is gone (finding 90). The trade: such a
  sound starts 1 to 28 simulation ticks late the first time it is heard (finding 90), and a stop that arrives while it
  is still loading now cancels it. A stop for a sound that was never loaded no longer loads it.
- **Less memory churn per frame.** Seven more per-frame allocations are gone (corpse physics, corpse animation
  copies, layer lists, placement matrices, the healing beam and the HUD's vertex array). On the same recording the
  render thread went from 1.21-1.26 MB to 0.94-1.01 MB allocated per frame (finding 91), and all threads together
  from 2.50-2.98 MB to 1.54-1.83 MB per frame (finding 91), with fewer garbage-collection passes in 60 seconds
  (1,631-1,903 to 945-1,124, finding 91). Frame times did not change measurably, so this release makes no frame-rate
  claim for it.
- **Developer notes.** Findings 90 and 91 and risks B568, B570 and B574 in the repository's `docs` folder record how
  these were measured.

## Changes in 0.1.0-beta.47

Released 2026-10-21.

- **The viewer draws faster.** In first person on the author's `cp_process_f12` recording, a frame went from about
  16.5-17.1 ms to about 14.5-15.3 ms, and with nothing in view from about 7.3 ms to about 5.6 ms. The largest single
  part was a one-millisecond wait after every frame that served only accessibility and test tools. It now runs only
  when such a tool is attached to the window.
- **Less memory churn per frame.** Memory allocated per frame fell from about 7.7 MB to about 5.1 MB over all threads
  (the render thread from about 4.0 MB to 2.2 MB), because skeleton poses and inverse-kinematics lists are reused.
  This also shortens the collector's pauses.
- **Fewer playback hitches from sounds.** Weapon draw and reload sounds are loaded while the demo loads instead of
  the first time they play. On that recording, misses during play fell from 12 a minute to 4.
- **A saved screenshot appears only when the whole image is on disk**, so a tool or a file watcher can no longer pick
  up a half-written PNG.
- **A particle effect whose owner is out of view for a while and then returns is no longer lost.** Before, it stayed
  gone until you scrubbed.
- **Developer options.** `--measure` also prints the memory allocated per frame by the render thread, and lists
  stalls beside whether the whole process paused.

## Changes in 0.1.0-beta.46

Released 2026-10-21.

- **Large demos open faster.** Building the timeline for a 58 MB match (the `cp_process_f12` recording) went from about
  170 seconds to about 100 seconds on the author's machine, with the same memory use.
- **Fewer hitches during playback.** Surface sounds (footsteps, impacts, scrapes) are decoded while the demo loads
  instead of the first time they play. Rocket-jump smoke effects that had already finished are no longer rebuilt all at
  once after the camera moves.
- **Particle effects follow the game's rules for what is drawn and what sleeps.** An effect that is out of view is not
  drawn and goes to sleep after a few seconds, as in TF2, and one frame of particle simulation is limited to 0.1
  seconds, as in the game. On the author's f12 test the picture is unchanged: the comparison images differ only by the
  frame-rate counter and nine pixels that are off by two shades out of 255.
- **Developer option.** `--measure` prints new lines for JIT compilation and for particle work per frame.

## Changes in 0.1.0-beta.45

Released 2026-10-20. Betas 0.1.0-beta.16 to 0.1.0-beta.44 were never published, so this is the first public build since beta.15. The
sections below cover every change since, one per version.

- **`--shot` writes a companion file beside the picture.** `--shot out.png` also writes `out.png.json`: the demo's
  file name and its sha256, the map, the tick, the camera, the view size, the settings that differ from their
  defaults, the build and the command line (file names only). You can rebuild a capture from it later (D226).
  Deleting a screenshot from the viewer's tidy-up deletes its companion too. The F12 key writes one only in a
  Debug build.
- **`--like <shot.png.json>` reproduces a TF2 capture.** Give it the companion file of a TF2-side capture and the
  viewer takes its tick, camera, view size and console variables, and its demo too, from the file's folder, when
  you name none. A `--tick` or `+cvar` you pass still wins; the camera and view-size environment variables do not.
  If the demo you open is not the one the file names (different sha256), the viewer warns and still shoots. A
  file with a bad camera, or one whose demo is a path rather than a file name, is refused with the reason.
- **Static props are no longer walked every frame.** A map's static props (1,353 on `cp_process_f12`) are filed
  once and only the ones in view are posed; the picture is identical pixel for pixel in the two golden pairs
  taken (finding 83, item 1). Measured on one machine, on f12 at tick 30000 in a Debug viewer, looking at nothing
  (`TF2VIEW_CAMERA="1613 -2821 154 89 0"`): the simulate phase fell from 1.2-1.4 ms to 0.5-0.7 ms a frame and
  the draw-list phase from 0.4-0.6 ms to 0.1-0.2 ms. The whole frame ranged 7.7-9.0 ms before and 6.0-9.4 ms
  after, with other work on the machine, so quote the phases, not the frame. A static prop you look at is still
  animated when it has an animation, which the game does not do (B560).
- **A demo whose map is missing still opens**, and the status bar says why (D224). The viewer fetches a map it
  lacks, so you should rarely see this. TF2 itself refuses such a demo. **Unverified:** that the message reaches
  the status bar on every path (see *Known gaps*).

- **`TF2VIEW_VIEWPORT_SIZE`** (`"1280x720"`, WIDTHxHEIGHT) sizes the 3D view itself; the window grows around it,
  so the view is that size at any display scaling. A value that does not parse is logged and ignored. For scripted
  captures; `--help` lists it.
- **Demo voice plays.** Voice chat recorded in a demo is heard through five voice channels, as TF2 plays it; a sixth
  speaker at once is dropped, as in the game. `voice_scale` and `voice_enable` are read. Not yet ported: the
  lowering of other sounds while someone speaks and the speaking indicator (B549, see *Known gaps*).
  Not checked by ear in a played demo.
- **`snd_musicvolume` lowers music**, as TF2 does: the sounds with a `#` in their name and no distance falloff,
  including map soundscapes, and a change reaches music already playing (B545).
- **Animated props draw their real pose.** A door or a resupply locker that animates is now posed by its bones
  instead of from one stored copy per animation step. Before, the last step of a one-shot animation blended toward
  the closed pose, so on f12 a door at tick 6520 drew shut where TF2 draws it open (finding 80). The change is
  not measurable in frame time: eight 20-second runs on f12 at tick 30000 averaged 40.1 ms (before) and 40.3 ms
  (after). A few props still differ slightly; see *Known gaps*.
- **A building or prop shows its state at the moment you are watching**, not the demo's last one. Its model, item,
  class, team, parent, owner and attachments are read for the current tick. On f12 a sentry (entity 457) drew its
  end-of-demo level 3 at tick 66600, where it was level 1 (B548).
- **Parts that move with a door are placed and lit where the door puts them.** Every child of a `func_door` on
  badwater, upward and vigil was lit from its own offset, and a grandchild was drawn only one level deep (B551).
- **Effects end where TF2 ends them.** An effect whose owner went dormant now stops emitting and fades, and one
  nothing is drawing sleeps, as TF2's particle code does, where they used to hang in the air and pile up. On f12,
  60 seconds from tick 30000, live effects stayed between 8 and 41 where they had climbed from 65 to 199
  (merge `3315abde`; finding 79). A seek replays the effects as playing does (D221).
- **Particles step once per frame on that frame's own points and time**, as TF2 does (D221, B539).
- **Smoother playback on a busy scene.** A dead player's physics was rebuilt every frame: 48.7 ms a rebuild, about 1 ms
  now. Below that, TF2's HUD texture sizes are read once, and a first-person arm nobody can see is not posed.
- **Less memory on a map.** Measured on f12, a Debug viewer, `--measure 20` (finding 80); run-to-run spread is
  about 400 MB, and the figures are one change each, not a sum:
  - A map's screen overlays decode their animated normal map once, not once per frame: the load's transient peak
    fell from 2,245 to 940 MB, the viewer's peak working set from 9.3 to 7.6 GB and peak private bytes from 11.1 to
    9.5 GB.
  - The allocation fixes behind finding 80's "after the four fixes" re-census (particle lookups, face flex
    arrays, decals, sound conversion; the finding lists each) took the large allocations of 20 seconds of playback from 1,867-2,241 MB to 67-87 MB; private bytes at the end of
    playback went from 10,689 to 8,494-8,733 MB and the working set from 8,170 to 6,015-6,249 MB.
  - Sounds are held as 16-bit, and the sound cache is capped at 512 MB, least recently used out first (the cap is
    our figure; TF2's is not in the SDK). WAV memory 387 to 194 MB; private bytes at the end 8,493-8,514 to
    8,298-8,305 MB.
  - Animated props from bones (above): private bytes at the end 7,378 and 7,370 MB before, 6,045 and 6,087 after.
  - A map load reads each texture file once, particle definitions are one compact copy per TF2 install
    (managed heap after a load, 1,026.0 to 934.2 MB), and a block texture's upload no longer copies its mip levels.
  - **The load's peak did not move**: the upload still peaks at 9.3-11.1 GB private bytes in those runs.
    The six-versus-six figures under *Requirements* have not been re-measured.
- **A map's own particle file is read** (`maps/<name>_particles.txt`, or `particles.txt` in the map), so a community
  map's custom effects appear, as in TF2 (B554, finding 81). **A particle declared twice keeps the later
  definition**, which TF2 does and the viewer did not, so 30 stock effects now come from a different file than
  before: `ExplosionCore_MidAir` and four `Explosions_MA_*` (now `bigboom.pcf`), the eleven `_unusual_parent_*`
  (now `weapon_unusual_energyorb.pcf`), `blood_decap`, `taunt_gasblast_steam`, `mini_firework*`, the three
  `speech_medic*` and others (B555). Not compared on screen in a demo.
- **The stock HUD is closer to TF2's** (finding 78; it applies when you do not pass `--hud`): the ammo and
  class backgrounds take their shape, soft edge and outline from the game's masks instead of flat blocks; the
  class background follows your team (it was red for a BLU player); the class model stands in its activity pose;
  HUD colors are gamma-corrected, which TF2's tan text needs; the ammo number paints over its shadow (B552); and
  a medic gets the ÜberCharge meter. The class portrait is drawn at tone-map scale 1, which accounts for its being
  about 20 luma darker than TF2's. The ammo golden is live (B552); the class and ÜberCharge goldens stay
  Explicit (B559): whether the portrait now matches TF2's is for those goldens to show.
- **The program has its own icon**, a film reel with a play hub in brown and gold, replacing the Windows default.
- **Developer options.** `--measure` also prints the GC's own memory and the large allocations by type.
  `--windows` (in `--help`) walks the demo into 2-second checkpoints and logs, per seek, what a window cost and
  whether it matched; nothing drawn changes (D217).

## Changes in 0.1.0-beta.44

- **Volume control.** View > Volume sets the sound volume in tenths, and `volume` works as in TF2: in a config,
  as `+volume 0.5` at launch, and in binds such as `bind m "toggle volume 0 1"` or `incrementvar volume 0 1 0.1`.
  The menu remembers its choice. **The viewer now goes silent while another window has focus**, as TF2 does by
  default; untick View > Volume > Mute when not focused, or set `snd_mute_losefocus 0`, to keep the sound
  (D218). `snd_musicvolume` and `voice_scale` are accepted but change nothing yet (B545).
- **A key that sets a console variable now takes effect immediately.** Binds like `bind x "cl_showpos 1"`, and alias
  toggles that set a variable, used to change nothing on screen. They now apply live, as a launch option does.
- **`toggle`, `incrementvar` and `multvar` work in binds**, the same way TF2 runs them: `bind x "toggle cl_showpos"`
  turns the position readout on and off, and `bind y "incrementvar cl_showpos 0 2 1"` cycles it.
- **The Settings menu and your key binds now agree.** A bind starts from whatever the menu last set, so turning the
  position readout on in the menu and then pressing a `toggle cl_showpos` key turns it off on the first press, and a
  value a key sets shows as checked in the menu.
- **A console variable reads back the way TF2 stores it.** The value is kept as you typed it. The exception is a
  variable with limits that your value went past: it then reads back as the limit. Three variables have limits:
  `viewmodel_fov` (0.1 to 179.9), `cl_interp` (0 to 0.5) and `mat_vsync` (0 to 1). This matters to `toggle` with a
  list of values, which moves on from the value the variable actually holds. A variable the viewer does not
  implement is also remembered once, not twice (B543).
- **Keyboard binds from your config now work.** Before, only mouse buttons and the free camera's movement keys reached
  your binds, so a keyboard key bound to `toggle`, a ConVar or an alias (such as a scoreboard toggle) did nothing, or ran
  the viewer's own shortcut for that key instead. Every key now goes to its bind, as in TF2; where your config binds a
  key the viewer also uses, your bind wins. Escape always leaves full screen (B547).
- **The viewer sleeps when another application is active, and the menu no longer writes launch options.**
  Along with the muting above, the viewer now sleeps when it is not the active window (`engine_no_focus_sleep`),
  as TF2 does, and wakes when you return. Choices made in the menus are remembered as settings only; they are
  never saved as launch options (D218).
- **A long match needs much less memory for its timeline.** The timeline now shares what does not change from
  one moment to the next. On the f12 demo it fell from 2,948 MB to 1,235 MB, with the picture and every answer
  unchanged (D217).
- **TF2's spectator panel on SourceTV and spectator-view demos.** With `cl_use_tournament_specgui 1` in your
  config you get the tournament player cards (name, health, respawn time, charge, portrait, team border);
  otherwise you get TF2's stock bars, as the game does (B516).
- **`mat_hdr_level 1` draws as TF2 does:** low dynamic range with bloom, no longer the same as level 0 (B537).
- **The sun's glow is drawn.** Sprites and particles also take the right brightness scale under the tone map,
  so tinted sprites are no longer too pale (B378).
- **A medic's heal beam, seen from the medic's own eyes, starts at the weapon's muzzle** instead of at the
  camera (B539).

## Changes in 0.1.0-beta.43

- **A paused demo no longer plays footsteps or other animation-event sounds.** Before, a demo that opened paused
  sounded the opening tick's footsteps (or not, depending on when the window changed during the load), and a seek
  made while paused sounded the steps at the new tick. TF2 fires no animation event on a paused frame, and now the
  viewer does not either. On the first frame after you press play, each player may sound one catch-up step. That
  is what TF2 does (B541).
- **`--spectate` with a name nobody has warns once.** The log line "is not playing at tick ... following the
  default" was written on every check, over a hundred times before a capture's first seek. It is now written once
  for each absence (B540).
- **Keys work again after a menu item is picked by a screen reader.** Picking a menu item through UI Automation
  left the window in menu mode: Home and End on the speed slider did nothing, and SPACE opened the title bar menu
  instead of switching the camera, until you clicked somewhere. The viewer now leaves that state by itself (B542).

## Changes in 0.1.0-beta.42

This release closes the gaps found by laying the viewer's picture beside TF2's for one moment of one demo (chase
and in-eye views of a demoman), and by reading more of your config the way the game reads it. Players, heal beams,
glows and the chase camera change the most.

- **Soldier and medic jumps play again, and medics walk in the air.** A line in each class's script that the game
  treats as a comment had been read as a setting, so every soldier and medic jump drew the standing reference
  pose and medics never took the air-walk pose (B523).
- **Canteens draw their empty skin**, not the team's skin, outside Mann vs. Machine (B523).
- **Medigun heal beams are brighter and the right colour.** The glow on the patient was too pale and too thin.
  A beam you land on by seeking now follows where its two ends were, a beam that has just been released keeps
  moving as the game's does, and a beam ends on the patient where he is drawn (B523, B527, B538).
- **Overhealed players show team-coloured pluses**, and a running patient sheds a trail of them (B538).
- **Tinted sprite particles are more saturated everywhere.** The game converts a particle's tint from gamma and
  the viewer had not, so every tinted sprite particle, not only the heal beam, was drawn too pale. This was seen
  on screen on the heal beam only (B538).
- **Particle cards honour their material's size and fade limits**, so a card very near the camera shrinks and
  fades out as in the game (B529).
- **A paused frame keeps heal beams and pluses behind a moving patient**, as the game does, where it had put
  them on him (B538).
- **Chase camera.** It pulls in at walls and eases back out when paused or after a seek instead of snapping to
  full distance, and it stops at another player standing behind the target (B528, B533).
  `spec_autodirector 0` in your config gives the fixed-direction chase the game shows on SourceTV demos, which
  looks along the map and does not turn with its target (B535).
- **Glows follow the game's depth rule.** The covered share of a glow is measured over the game's depth range,
  and `r_dopixelvisibility 0` in your config gives line-of-sight glows, as in the game (B378).
- **More of your config is honoured:** `mat_hdr_level`, `spec_autodirector`, `tf_use_min_viewmodels`,
  `mat_specular`, `mat_fullbright` and `r_dopixelvisibility`. With `mat_hdr_level` 0 or 1 the map is drawn from
  its low-dynamic-range lighting with no tone mapping, as the game does (a change takes a map reload). While a
  demo plays the game uses `viewmodel_fov_demo`, not `viewmodel_fov`, and so does the viewer. The demo's own
  `sv_restrict_aspect_ratio_fov` is read for the widescreen field of view (B537, B525, B535, B378, B518).
- **Viewmodels bob while the demo plays**, and `tf_use_min_viewmodels` draws the minimized viewmodels (B525).
- **Reflections.** Cosmetics take `$envmapfresnel`, and a shiny model's reflection loses the contrast and
  saturation shaping the game does not apply to it (B521).
- **Blended terrain with a second normal map is lit through both**, and blended terrain under water uses the plain
  blend, as the game does (B514).
- **Material and script text is read the way the game reads it.** Seven materials regain settings that an empty
  value had cut off (a gold Tomislav, two zombie skins and others), and 83 settings take their PC value instead
  of the Xbox one. A `.cfg` is read as the game reads it, so `bind k ""` and alias bodies come out right
  (B524, B532).
- **The floating health icon and target id follow the player where he is drawn**, and medigun sounds start from
  the drawn position, where both had led him by the interpolation delay (B526, B531).
- **Auto-exposure adapts at the game's rate during playback.** It had been starved of its measurement, so the
  scene's brightness lagged. A `--shot` no longer waits long for it (B520).
- **Headless runs fail loudly.** A path split by spaces, or `--spectate` with a name nobody has, exits with a
  non-zero code and a message instead of capturing the wrong thing (B522). A dead player named by `--spectate`
  is shown from behind, as SourceTV shows one.
- **The lighting-only debug view (`mat_fullbright 2`) matches the game's brightness.** It had been about 2.3 times
  too bright (B539).
- The `--help` text for `--spectate` now says a dead player is shown from behind and that a name nobody has
  exits 1 with `--shot` or `--measure` (B522).

## Changes in 0.1.0-beta.41

This release is about making the picture match TF2's. Brightness, glow and light now follow the game's own rules
in many places, so most scenes look different from beta.40 (usually brighter or closer to the game's).

- **Widescreen field of view matches TF2.** On a wide window the world's field of view is widened by the aspect
  ratio as the game does it, instead of staying at the 4:3 value (B518).
- **Left-handed viewmodels flip.** A weapon the game draws mirrored, or a spectated player who has
  `m_bFlipViewModels` set, is mirrored in first person. Your own `cl_flipviewmodels` setting is read for the
  recorder (B515).
- **Bloom.** The glow around bright areas such as the sun and the sky is drawn, driven by the map's tone-map
  settings, as in the game (B514).
- **Auto-exposure.** The scene's brightness adapts to what you are looking at and settles over a moment, as in
  the game, instead of staying at one fixed exposure. The sky takes the same brightness scale as the world, and a
  screenshot of a still waits for the exposure to settle before it is taken (B514, B519, B520).
- **Lightmaps keep the game's full range.** Very bright map light (overbright) is kept instead of being
  clipped, so lit areas that were flat now show their gradation (B514).
- **Surfaces with bump maps are brighter, as in the game.** Their baked light is normalized the way the game
  does it, which lifts bump-lit walls and floors (B514).
- **Blended terrain edges follow the blend texture.** Where two ground materials meet, the edge follows the
  material's blend-modulate texture rather than a straight fade (B514).
- **Props with bump or shiny materials are lit like TF2.** They take the map's light at their position instead
  of baked vertex colours, and props under the open sky pick up the sun (B514).
- **Tinted model materials are darker, and unlit ones take no light.** A model's colour tint now acts in the
  right colour space, which darkens tinted and painted models, and cards the game draws unlit (such as
  3D skybox trees) no longer pick up baked shading (B514).
- **Player and model skin shading is always half-Lambert**, as the game's skin shader draws it, so the shadowed
  side of a player or weapon is softer (B514).
- **Reflections on models are weaker where the game masks them.** A shiny model's reflection is masked by its
  texture the way the game masks it, and a plain model's reflection tint acts in the right colour space. Pipes,
  lamp fixtures, weapons and players lose a reflection that was too strong (B521).
- **Glows fade by how much of them is covered.** A lamp halo or sprite glow partly hidden by a wall or a model
  is dimmed by the covered share and fades in and out, as in the game, instead of switching on and off (B378).
- **Glowing sprites, beams, halos and trails match TF2's brightness.** They are now added the way the game adds
  them, which is brighter over dark surfaces. Lamp spotlight shafts also take the right brightness and fade out
  along their length, where they had been near-solid white cones (B521).
- **Map lighting shifts by up to one lightmap texel on every brush face.** Shadow edges and light now sit where
  TF2 puts them, instead of being squeezed toward one corner of each face. This changes the look of nearly
  every map slightly (B521).
- **The viewer reads more of your config.** `cl_flipviewmodels`, `mat_disable_bloom`,
  `mat_force_tonemap_scale` and `cl_drawhud` now take effect, read the way the game reads them (B515, B514).
- The `--help` text for `TF2VIEW_WINDOW_POS` and `TF2VIEW_WINDOW_SIZE` now shows the formats the viewer reads
  (`85,78` and `1576x889`) (B517).

Releases 0.1.0-beta.28 to 0.1.0-beta.40 were trimmed from this file to stay under GitHub's release-body limit: see the history of this file in the repository.

## Changes in 0.1.0-beta.27

- **Soundscapes switched by map triggers now play.** A `trigger_soundscape` volume linked to an
  `env_soundscape_triggerable` changes the ambience when you enter or leave it, as in the game (71 such
  soundscapes on the installed maps) (B483).
- **First person on the recording player plays the soundscape the demo recorded,** exactly, tick by tick. The
  free camera, other players and SourceTV views still work the soundscape out from the camera position (B483).
- **A soundscape with no `radius` key now has radius 0 and never wins,** as in the game's own code. Ambience that
  used to play on some maps because of that missing key may now be silent (B483).

## Changes in 0.1.0-beta.26

- **Sounds a map ships in its own file now play.** Ambience, water and the like that live only inside the map
  (pl_venice has 35) were silent; the viewer now looks in the map first and then in your install, as the game
  does (B485).
- **A map's own sound script overrides the stock entries.** `maps/<map>_level_sounds.txt` is read for the map
  being played, and an MvM map reads its four MvM scripts; where two scripts name the same sound, the later one
  wins, as in the game (B485).
- **Workshop maps find their sound script:** the map name is cleaned the way the game cleans it, so a workshop
  map's `_level_sounds.txt` is no longer missed (B485).

## Changes in 0.1.0-beta.25

- **The crosshair hides when TF2 hides it:** during an active minigame, under the match summary, while the
  player is frozen, and during the countdown before a competitive or casual round. The Ambassador's crosshair
  now scales as in TF2: 0.75 at rest, 2.5 times after a shot, shrinking back over half a second. Approximations
  are listed under *Known gaps* (B500).
- **Footsteps now play in 2007-2009 demos.** They were silent for every player in those demos, because the game
  changed its player flag bits between builds and the viewer read the later layout. The viewer now takes the
  bits from each demo's own schema. The same fix corrects the first-person water-jump prediction in old demos
  (B501).

## Changes in 0.1.0-beta.24

- **A file that is not a demo now fails fast, with the reason.** The header is checked first, as TF2 does, and
  the message reads `<file> has invalid demo header ID.` A Git LFS pointer (a demo cloned without `git lfs
  pull`) gets a hint to run `git lfs pull`. The viewer window shows the reason in its status bar and stays
  usable; `--shot` and `--measure` exit with code 1 and the reason on standard error instead of hanging; the
  command-line tool prints one line, `error: <path>: <reason>`, and exits 1, with no stack trace. A demo that
  is merely cut short still opens, as before (B499).

## Changes in 0.1.0-beta.23

- **`+cl_game_folder <path>` on the command line** sets the TF2 `tf` folder for that run only, without saving
  it. Order of precedence: `TF2_FOLDER`, then `+cl_game_folder`, then `settings.cfg`, then Steam detection (B498).
- **Menu shortcut labels follow your config after the startup folder pick:** picking the TF2 folder at startup
  reloads your TF2 config, and the menu now shows its keys rather than the defaults (B498).

## Changes in 0.1.0-beta.22

- **Pick your TF2 folder from the viewer; no environment variables.** When the viewer cannot find TF2 through
  Steam, it opens a folder picker at startup for your `tf` folder (the folder above it also works). **File > TF2
  folder...** changes it later; a demo already open keeps its game files until the next start. The choice is saved
  as `cl_game_folder` in `%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`, in TF2's own config syntax. Cancelling the
  picker saves `cl_game_folder_ask 0`, so you are not asked again on every launch. `TF2_FOLDER` still overrides
  everything, for scripts.
- **Screenshot folder:** `cl_screenshot_folder` in `settings.cfg` sets where screenshots go. The
  `TF2VIEW_CAPTURE_FOLDER` environment variable, which nothing read, is gone from `--help`.

## Changes in 0.1.0-beta.21

- **Particles behave as in TF2:** effects start with their initial particles, long frames are simulated in the
  game's smaller steps, a burst that hits its particle limit keeps the rest for later, and random values are drawn
  in the game's order. HUD particle and model panels each get their own randomness.

## Changes in 0.1.0-beta.20

- **Demos from late 2011 to early 2013 decode:** protocols 18, 19, 21 and 22, the era of the ESEA Season 10 to 12
  LANs and Insomnia 46, now decode correctly. Their sounds and decals were misread before.

## Changes in 0.1.0-beta.19

- **Map ambience on community and event maps:** a map that ships its own ambience script (71 of the installed maps,
  koth_lazarus and pl_venice among them) now plays it. Proxied ambience follows its master as in TF2, and sound
  levels outside the game's range fall back to normal as the game does.

## Changes in 0.1.0-beta.18

- **Beams, ropes and sprite trails now draw:** spotlight shafts and other beams, the ropes and cables hung in maps
  (sagging and swaying as in TF2), and projectile sprite trails as the ribbon the game draws rather than a single
  sprite.
- **`--measure` works with the frame-rate meter off:** the frame-rate log no longer goes silent when `cl_showfps`
  is 0.

## Changes in 0.1.0-beta.17

- **No more footsteps while paused:** a paused demo, or moving the camera while paused, kept replaying the players'
  last footsteps every frame. Each footstep now plays once, when the animation reaches it, as in TF2.

## Changes in 0.1.0-beta.16

- **Map ambience, as TF2 plays it:** ambient loops play at their own pitch (Halloween maps are pitched down), sounds
  placed in the map fade with distance, each placed sound plays at the spot the map gives it, and a sound shared by
  two areas carries on as you cross between them instead of playing twice. Loops with no volume set stay silent, as
  in the game.
- **Particles:** every effect draws its own random values, so two rockets or two explosions no longer look
  identical; a rocket's smoke puffs spread along its path between ticks instead of stacking on the rocket.
- **HUD:** the round timer shows up to ten time bonuses at once, and its labels appear as soon as the timer is
  picked up in setup and overtime. The ammo count hides for Halloween ghosts, in minigames and under the match
  summary.

## Changes in 0.1.0-beta.15

- **What gets drawn, the engine's way:** models are kept in the map leaves they touch and gathered per visible leaf,
  so only what TF2 would draw is posed and drawn. Models in the 3D skybox now draw in the sky.
- **See-through models** keep the translucency their model declares, as TF2 does; a skin change no longer turns a
  model see-through.

## Changes in 0.1.0-beta.14

- **HDR, as TF2 picks it:** maps with HDR lighting draw TF2's integer-HDR path; maps without it draw their LDR sky.
- **Skies:** HDR sky textures, half-float skies and `$color` tints draw as in TF2, and the Halloween sky faces load.
- **Water reflections** keep reflected light the way TF2's integer-HDR reflection view does.

## Changes in 0.1.0-beta.13

- **Overlay fading:** only overlays whose material reads vertex alpha fade out with distance, as in TF2; the rest
  stay solid and disappear at their maximum distance (848 overlays across the stock maps).
- **Scenes:** every compiled scene is read exactly as TF2's loader reads it, including the two engineer
  jackhammer-rodeo scenes the game itself misreads.

## Changes in 0.1.0-beta.12

- **Sprites:** every sprite render mode draws the way the game draws it — glows ignore depth, normal mode is opaque,
  additive-fractional-frame sprites draw twice, and the alpha-as-grey mode uses the texture's alpha.
- **Flinches:** a flinch a model places at its first sequence is skipped as in TF2, rather than replaced by the
  chest flinch.

## Changes in 0.1.0-beta.11

- **Water:** water now reflects and refracts the world as TF2 draws it — reflection and refraction views with the
  game's fog, cheap-water distance fade, waterline view and animated normal maps.
- **Keyboard after the File menu:** opening a file dialog from a File menu expanded by a screen reader no longer
  leaves every key going to the menu bar.
- **Movement:** the recorder's re-simulated movement only steps up over ledges when the game allows it, as TF2 does.

## Changes in 0.1.0-beta.10

- **See-through surfaces:** glass, grates and other translucent world surfaces draw in the game's order, leaf by
  leaf as the world is walked, and surfaces facing away from the camera are no longer drawn.
- **Water sort order:** surfaces above, below and across the water line draw in the game's group order, for the
  world, its overlays and its see-through surfaces.

## Changes in 0.1.0-beta.9

- **Stances:** aiming, deployed and air-dash crouch poses are drawn as the game picks them — a scoped sniper, a
  spun-up heavy, a scout crouching after a double jump — and a round's losers crouch-idle as in TF2.
- **Voice and custom gestures** now play their animations instead of being skipped.
- **A model missing an animation** shows the pose the game shows for it, rather than a substitute this viewer chose.

## Changes in 0.1.0-beta.8

- **Animations follow the weapon and item:** crouching, reloads and attacks use the activity the game picks for the
  class, the weapon's role and the item's own animation replacements, and a gesture takes the player's posture at the
  moment the game plays it.
- **Point-of-view demos:** the recorder's predicted speed now drives everything that reads it, including the spy's
  cloak fade.

## Changes in 0.1.0-beta.7

- **Point-of-view demos:** your own recordings now read the string tables the demo stores when recording starts, as
  the game does. The 3D skybox fog, step height and viewmodel visibility come through, and models, sounds and
  cosmetics loaded before you hit record are no longer missing.
- **Overlay order:** overlays are drawn in the order the game draws them each frame, from what is in view, including
  on displacements and translucent surfaces, so overlapping overlays stack the way they do in TF2.
- **Safer file lookup:** a loose file outside the game folder can no longer be reached through a folder whose name
  starts like the game's.

## Changes in 0.1.0-beta.6

- **Decals and overlays:** overlays fade out at the distance the map sets for them, and decals sit on surfaces with
  the game's own depth offset, so they no longer flicker or show through.
- **Player animation:** each class plays its own activity for a weapon, as the game's activity table maps it, and
  gestures replace the base animation where the game replaces it. Class jump behavior is part of the decode, so
  crouch and landing poses follow the class.

## Changes in 0.1.0-beta.5

- **Fog:** maps now draw their fog, using the fog controller the game picks for the recording player, with radial
  fog where the server enables it and the 3D skybox's own fog.
- **Model lighting:** a model lit by more than four lights keeps the rest as ambient light, as the game does, instead
  of dropping them; lights are ranked by brightness the way the engine ranks them.

## Changes in 0.1.0-beta.4

- **Landings:** players play the landing animation after a jump, as the game does — demoman, heavy, pyro, engineer,
  sniper and spy after any jump, and every class after a rocket or sticky jump. A player crouching through the end of
  a rocket jump is drawn standing, as TF2 draws him.

## Changes in 0.1.0-beta.3

- **Overlay layers:** overlays draw in the layers the mapper gave them, one layer at a time, as the game does, so a
  marking placed on top stays on top (136 stock maps layer their overlays, e.g. cp_badlands, cp_dustbowl, cp_granary).

## Changes in 0.1.0-beta.2

- **POV demos:** the recorder's own body now moves the way the game predicts it. His recorded inputs are
  re-simulated between packets, covering items, surfaces, doors, buildings, water, taunts, karts, stuns,
  parachutes and grappling hooks. His legs turn smoothly every frame instead of stepping each tick.
- **Steam on any drive:** the viewer finds TF2 wherever Steam records it, not only under Program Files.
  `TF2_FOLDER` overrides every lookup.
- **File > Export assembly / Compile assembly**, the same text and byte-identical rebuild as the CLI.
- **Very large demos** decompile in under 100 MB of memory.
- `demo_*` settings in your config take effect without reopening the demo.

Tf2DemoSalvage is a public beta. Tf2DemoSalvage reads Team Fortress 2 `.dem` files from any period of TF2's
history, including demos the current game client can no longer play, because it decodes each demo
against the entity schema the demo carries rather than one hardcoded for a single era.

This is a **beta**: decoding is well tested; the viewer is usable and still visibly different from
the game in places listed under *Known gaps*.

## What is in the zip

| folder | program | what it does |
|---|---|---|
| `cli/` | `tf2demosalvage.exe` | Decompiles a demo to text and compiles the text back to a demo. |
| `viewer/` | `tf2demoview.exe` | Plays a demo back in 3D with the game's own maps, models, materials and sounds. |

### The command-line tool

```
tf2demosalvage <demo> -t [-e] -o out.txt     readable trace, message by message (-e expands entity snapshots)
tf2demosalvage <demo> -s                     summary
tf2demosalvage <demo> -j -o out.jsonl        JSON Lines
tf2demosalvage <demo> -a -o out.asm          assembly text, which compiles back:
tf2demosalvage out.asm -c -o rebuilt.dem
tf2demosalvage --help                        every option
```

The decoded form goes to standard output and stays pipeable; diagnostics go to standard error. Memory
does not grow with the demo's size: 44 to 51 MB for demos of 9 MB, 1.3 GB and 2 GB (measured 2026-10-01).

### The viewer

Open a demo from the window, or pass it on the command line. `tf2demoview --help` lists every flag and
environment variable. Your own TF2 config (`.cfg`, or a mastercomfig-style `.vpk`) works as-is for
key bindings; commands the viewer does not implement are ignored rather than rejected. The viewer's own
settings (TF2 folder, screenshot folder, chosen HUD) live in `%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`;
environment variables are for scripts and debugging only.

The File menu also has **Export assembly** (the open demo as text) and **Compile assembly** (text back
to a byte-identical demo), the same as the command-line tool's `-a` and `-c`.

## Reporting problems

The viewer writes one log per run to `%LOCALAPPDATA%\Tf2DemoSalvage` (`viewer-<date>-<time>-<id>.log`,
newest 50 kept). Send the newest one with the demo's name and what you did. The command-line tool
writes no log file; send its console output.

## What has been verified

Each claim below is a measurement, not an expectation.

- **Merge gate (beta.72):** each merge in this release ran phase 1 with every assembly at or above its floor and 0 failed, then the UI suite. The D283 and D284 merge (gated at 3012edb8e) read core 6249, scene 5848, animation 5473, presentation 2646, content 2226, rendering 1843, audio 673, corpus 333, viewer 231, cli 75, logging 37 and fonts 6, and the UI suite gave 86 passed, 9 skipped (the golden HUD and HDR comparisons), 0 failed of 95. The last merge (B934, gated at a0b0111c5) had every assembly above its floor and the UI suite at 86 passed, 9 skipped, 0 failed of 95. Four merges (B931, B932, B890, B909's retro review) saw one UI test fail in the first run, two from another application holding the foreground and two from the jump stalls that B932 and B934 then fixed; the two foreground ones were another window on the desktop, which the project's rule does not file as the branch's (D262). The seek, the new player and the sound changes were read from tests and offscreen renders and logs, not looked at on a shown window, and the crit glow's comparison with TF2 is the only one made against TF2 itself.
  Nothing else in this release was compared with a TF2 frame on screen.

- **Merge gate (beta.71):** each merge in this release (B814, B811 with B816 on one stacked gate, B820, B822, B803 and B808, B821, B825, B823, B824, B831) ran phase 1 with every assembly at or above its floor and 0 failed, then the UI suite. The last merge (B831, gated at 996fbade4) had every assembly above its floor (presentation 2029); its first UI run, which the owner says they disturbed, failed one test (D262), and the rerun gave 85 passed, 9 skipped, 0 failed. The B824 merge (gated at 56cc77051) read presentation 2027; the B823 merge's gate read core 3293, scene 5421 and presentation 2011. The UI suite gave 85 passed, 9 skipped, 0 failed of 94 at the B803 and B808 merge and after, and 84 passed, 9 skipped, 0 failed of 93 before it (B814, B811, B816, B820, B822). The B821 merge's first UI run failed 61 tests after one viewer launch overflowed its stack in the item model panel's layout, a file that merge does not touch, and every later setup then failed; its rerun passed, and it has not recurred in the four gates since (B825, B823, B824, B831). Its cause is not known; under the project's rule a local UI failure that clears on the next run is not filed (D262). Each fix's test was red before its fix or under a recorded sabotage, as each entry's review sections in `docs/RISKS.md` record. The bind table, the menu's shortcut keys and the wireframe outlines were read from tests and offscreen renders, not looked at on a shown window. No lost device was provoked for B814, and no viewer run used the author's own configs for B820.
  Nothing in this release was compared with a TF2 frame on screen.

- **Merge gate (beta.70):** the last merge (B779, gated on 21bc50d27, main fae363344) passed all twelve assemblies with 0 failed: core 3171, cli 75, logging 37, fonts 6, animation 5455, scene 5344, audio 672, presentation 1760, content 2178, corpus 273, rendering 1743, viewer 187; the UI suite at 84 passed, 9 skipped, 0 failed of 93. The main before it (930b8f33b) passed the same way. The merges through B790 each reported every assembly at or above its floor with 0 failed; the last two (B785 and B786, B796 and B797) ran phase 1 on the combined main after their phase 2, and the B796 and B797 merge's UI rerun gave 84 passed, 9 skipped and 0 failed of 93 after a first run read LFS pointers in its worktree. The wireframe merge (B788 and B791) also gave 84 passed, 9 skipped, 0 failed of 93.
  Nothing in this release was compared with a TF2 frame on screen.

- **Merge gate (beta.58):** all twelve assemblies passed (core 2737, cli 75, logging 37, fonts 5, animation 5390, scene 3477, audio 383, presentation 1334, content 1896, corpus 242, rendering 1470, viewer 163), with the UI suite at 84 of 84 counted as 76 passed, 8 skipped and 0 failed (both phases ran on the release commit's code, 946e6cae). During this release's earlier gate on the water work, one UI test (a cursor-drift check) failed once by a single pixel on a shared desktop and passed alone and on a full rerun (docs/RISKS.md, the entry on the speed slider).
  The water, fog, decal and lighting changes are held by tests that read exact values and by the before/after boxes in *Changes in 0.1.0-beta.58*; the water and under-water changes were also compared against a TF2 capture of `ctf_2fort` at the same cameras, and the `koth_toxic` vat against one of its own. The decal-light and layer-order changes are not compared against real TF2 on screen.

- **Merge gate (beta.57):** all twelve assemblies passed (core 2737, cli 75, logging 37, fonts 5, animation 5378, scene 3424, audio 383, presentation 1330, content 1890, corpus 242, rendering 1340, viewer 159), with the UI suite at 84 of 84 counted as 76 passed, 8 skipped and 0 failed. CI on the merge commit 105e5584: Test and CodeQL green, annotations only the Ubuntu 26 runner notice.
  The decal, gesture and flex changes are held by tests that read exact values and by the figures in *Changes in 0.1.0-beta.57*; the gesture and decal changes are not compared against real TF2 on screen.

- **Merge gate (beta.56):** all twelve assemblies passed (core 2737, cli 75, logging 37, fonts 5, animation 5352, scene 3401, audio 383, presentation 1327, content 1861, corpus 242, rendering 1275, viewer 159), with the UI suite at 84 of 84 passed and 0 skipped. CI on the merge commit efd5d496 green with 2 annotations, both the notice that the runner label `ubuntu-latest` moves to Ubuntu 26 (no warnings, no errors; Test run 41055706448, CodeQL run 41055706449).

- **Output unchanged by the speed changes (beta.53):** the ranged face upload gave the same pixels as the whole stream in four frames of one model and from four sides of the laughing soldier (docs/measurements/2026-10-26-b597-flex-range.md).
  The bounded sky trace differed from the old one in 0 of 50,000 traces on the real map (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  The mode-2 queue verifier reported 0 changed after the ranged upload, with no positive control for the verifier itself (docs/measurements/2026-10-26-b597-flex-range.md).
  The threaded particle step is held by tests that compare it with the serial step, not by pixels (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
- **Not measured in beta.53:** a run on a quiet machine of the point-of-view seek costs after the B604 fix (docs/measurements/2026-10-26-pov-recorder-seek-scan.md), and the four parity changes on screen.

- **Memory and speed (beta.45):** every figure is in this section's memory and playback bullets
  with its run (f12, Debug viewer, `--measure 20`); sources are finding 80 and the merge commits named there.
  Not measured: a Release viewer's memory, p50 and p99 frame time (`--measure` prints means), and the six-versus-six
  match of *Requirements*.
- **Merge gate (beta.45):** all twelve assemblies passed (core 2661, cli 75, logging 17, fonts 5, animation 5339,
  scene 3173, audio 366, presentation 1227, content 1814, corpus 230, rendering 1178, viewer 152), with the UI suite at
  82 of 82 passed and six `[Explicit]` goldens not run (the two class-and-health portraits, the ÜberCharge meter, the
  lakeside sun, granary at level 0, and the golden-measure diagnostic). Presentation then gained 3 test cases and passed
  1230 of 1230. CI on the pushed commit was green.
- **Static props filed once (beta.45):** conformance tests cover the gather (facing away visits none, facing two
  of three visits those two, filed once over several frames, an entity as control). Golden shots before and after
  on f12 at tick 30000 (first person, and a free camera on the map's trees) are identical pixel for pixel outside
  the frame-time text (finding 83). Measured on one machine, shared at the time.
- **Capture companion file and `--like` (beta.45):** covered by tests of the written fields and of `--like`
  refusing a bad camera and a path-valued demo; the five committed TF2 goldens carry backfilled companions
  (D226). Not run against a live TF2 capture yet.
- **Merge gate (beta.43):** all twelve assemblies passed (core 2481, cli 75, logging 17, fonts 5, animation 5338,
  scene 2995, audio 295, presentation 988, content 1768, corpus 224, rendering 1128, viewer 135), and the UI suite
  passed 54 of 54. The paused-frame fix is checked by a conformance test written from the game's published source
  and by a UI test. **Not checked by ear in a played demo** (B541).
- **Picture parity (beta.42, B514 to B539):** the viewer was compared against the live game with a golden
  comparison on the f12 demo, and each fix above was made from the game's published source or its engine binary
  and covered by tests and the merge gate. Re-measured after these changes at tick 60000, as linear brightness
  over a 16 by 9 grid of tiles against the game's own screenshot from the same camera: the indoor comparison
  camera reads 96 to 102% of TF2 in every tile, and the outdoor camera reads 92 to 105% in every tile but one,
  whose difference is a control point's state. The merge gate and the UI suite (52 of 52) passed, and CI's Test
  workflow is green again. Players and weapons were compared with the game at one moment of that demo (chase and
  in-eye views of a demoman, near tick 63600), and the differences found were fixed except the heal glow cloud
  (see *Known gaps*). **Not seen on screen:** the viewmodel bob, which only moves while a demo plays, and most
  of the particle tint changes, which were seen on the heal beam only.

- **Refracting models (B506):** covered by the 0.1.0-beta.33 test suite and the merge gate. Refract trails cost no
  measurable frame rate on sanctum. No demo we hold contains a Bazaar Bargain, so this was not checked on a real
  demo; see `docs/RISKS.md` B506.
- **Early map fetch (B507):** covered by the 0.1.0-beta.32 test suite and the merge gate; see `docs/RISKS.md` B507.

- **Every protocol TF2 has shipped with that a demo could be found for: 11, 14, 15, 16, 18, 19, 21,
  22 and 24.** The test suite carries one demo per era and point of view, recorded on a client of
  that period: 2007 (build 3258, first-person and SourceTV), 2008 (build 3420, both), 2009
  (build 3862, first-person), 2011 (build 4604, both), 2013 (build 1729296, both) and a 2020 match.
  All decode and round-trip in every test run. Protocols 18, 19, 21 and 22 are verified on full
  2011-2012 ESEA and i46 recordings held in the local corpus only (builds 4735, 4743, 4833, 5126);
  committed specimens for them await short recordings on period clients. Protocols 12, 13, 17, 20
  and 23 have no known surviving demo, so they are untested.
- **Both points of view.** First-person (POV) recordings and SourceTV recordings decode alike; most
  eras above are tested with a POV and a SourceTV recording of the same session.
- **A census of 459 distinct real-world demos** (2026-09-30): the entity stage failed on none. At
  that time 214 passed every stage; every failure class it found has been fixed since (pause
  messages, demos cut off mid-command, Steam Voice audio, two 2010 SourceTV demos, the 2007 SourceTV
  schema cut, oversized files in the CLI). **The census has not been re-run since those fixes**, so
  the post-fix pass count is not yet measured.
- **Text round-trips to the identical file.** A demo decompiled to assembly and compiled back
  reproduces the original bytes, held by the test suite for every era above.
- **The TF2 folder picker and File > TF2 folder... menu item** are covered by unit tests of the folder
  precedence and validation and by the UI suite, which now runs on its own settings file and never touches
  yours (B497).
- **`+cl_game_folder` and menu shortcut relabeling** (beta.23) are covered by a command-line UI test and unit
  tests (B498).
- **Non-demo input** (beta.24): an empty file, a Git LFS pointer and an unrelated file are each refused with the
  header-ID message, and a truncated real header still opens; covered by unit tests and by the headless `--shot`
  exit code (B499).
- **Crosshair hiding and footsteps in old demos** (beta.25): the hide conditions, the frozen flag in 9-, 11- and
  32-bit flag layouts and the Ambassador scale are covered by synthetic tests with exact values; footsteps in
  the 2008 SourceTV and 2009 POV specimens went from 0 to thousands of steps, with the 2013 specimen unchanged
  as control (B500, B501).
- **Map-shipped sounds and level sound scripts** (beta.26): synthetic tests with exact values cover a map's file
  shadowing the install's, extending it, being forgotten on the next map, a later script overriding an earlier
  one, the MvM script order and workshop name cleaning; pl_venice's own wind sound is absent through the install
  and decodes once the map's file is read. Override order was settled by reading the game's sound-emitter
  binary (B485). Not yet checked by ear in a played demo.
- **Trigger soundscapes and recorded soundscape** (beta.27): synthetic tests with exact values cover trigger
  entry and exit, and the recorded parameters replacing the simulation; against a koth_lakeside POV recorded for
  this, every recorded soundscape entity matches on every tick in first person, with someone else's view as
  control. The game's missing-radius behavior was settled in its shipped engine binary (B483). Not yet checked by
  ear in a played demo.
- **Cloak and screen overlays (B508, B509):** covered by conformance and render tests and the merge gate. On the
  serveme SourceTV demo a cloaking spy rises to the 0.95 cap and reads as a red-tinted warp of the wall behind
  him; on a point-of-view demo the recorder's uber draws the red overlay at tick 95960. Compared by eye in
  `--shot` captures, not yet side by side with the game.
- **Cloak and Dagger for every spy, Your Eternal Reward corpses, Halloween stealth, animated overlays (B508,
  B509):** covered by conformance and render tests and the merge gate, each fix reverted alone and its own test
  reddened. A Cloak and Dagger spy running on an empty meter on pl_upward reads 0.5 at full speed (0.95 without
  the install's schema); the probe over eleven local matches found Cloak and Dagger on spies in eight and 39 Dead
  Ringer corpses, none cloaked. **No demo we hold has a Your Eternal Reward victim or the Halloween stealth
  spell, so those two were not checked on a real demo.** Not yet compared with the game by eye.
- **Camera monitors (B511):** covered by conformance tests and the merge gate. On the `koth_boardwalk` specimen,
  the middle stage mirror reads the soldier (R 83 G 46) with monitors on and a dark R 18 G 21 with
  `cl_drawmonitors 0`, checked by an output-level test. The extra pass cost about 0.2 ms of a 28 ms frame, inside
  that map's run-to-run noise. Not compared with the game by eye.
- **Face flex (B513):** covered by conformance tests and the merge gate, each part reverted alone and its test
  reddened. Medic 687 flex animation on `koth_product` (medic 12: 3,785 vertices differ from the no-animation
  control); scout voice-line lip sync on granary 2013 (2,548 vertices differ from the no-sentence control); soldier
  laugh taunt (7,965 to 8,105 vertices moving, furthest 1.79 units, none before the scene); spy corpse 24 wears its
  own face. Frame cost showed no difference beyond noise. Not compared with the game by eye.
- **Model tangent frame (B512):** covered by conformance tests and the merge gate, each part reverted alone and
  its own test reddened. On the serveme SourceTV demo, spy 7's lit pixels move with the frame (56 of 409) and his
  cloak refraction follows it (125 of 391). Frame cost showed no difference beyond noise. Checked by eye: the owner
  looked at a first-person capture of the f12 demo at tick 3000 on 2026-10-08 and said it looks fine.
- **Recorder landing sounds (B172):** covered by conformance tests and the merge gate. On the 2009 badlands POV
  demo, 4 landings are predicted, each within one packet of a hard landing the server's own fall speed shows, with
  the same volume; the server made 7. Not yet checked by ear in a played demo.
- **Rope impulse, shake, holiday lights, cable bump, dormant ends (B478):** covered by conformance tests and the
  merge gate; each fix was sabotaged and the right test reddened. Output level, on the 2011 viaduct SourceTV rope:
  the bump term against its own control, and bulbs drawn red on grey. Impulse (4 of 239 installed maps) is in no
  demo we hold, and the lcor sweep did not finish, so it is untested on a real demo. `ShakeRopes` is
  unreachable in TF2's server code. Not yet checked by eye against the game.
- **Refract trails** (beta.31): conformance tests cover the refract shader port, the trail batching and the frame
  copy; fog was read from the game's published shader source, with the fog colour taken unscaled (an
  interpolation). Not yet checked by eye against the game (B476).
- **Skip replay and multi-tick frame order** (beta.30): HUD and animation-event sounds in skipped ticks deal the
  wave deck as the engine's skip does; timings measured on the f12 demo (forward to tick 90,006 about +4 s,
  rewind to tick 50,000 about +0.9 s). Not yet checked by ear in a played demo (B504, B505).
- **Wave deck, frame order and skip** (beta.29): synthetic tests with exact values cover the deck, the
  within-tick order and the skip; on the f12 demo's 2,629 blasts in 876 three-wave blocks, each block is a
  permutation of its waves. Each part was reverted alone and reddened its test. Settled in the game's engine
  binary and published source (B503, B504, B505). Not yet checked by ear in a played demo.
- **Sound script values and draw order** (beta.28): synthetic tests with exact values cover the narrowed volume,
  pitch and sound level, the draw order, the per-foot footstep cache, the medigun pitch and the friction sound's
  channel and volume; a shipped script's volume is checked against the game's stored value. Each part was reverted
  alone and reddened exactly its test. Settled in the game's sound-emitter binary and published source (B487,
  B502). Not yet checked by ear in a played demo.
- **Voice from every era:** Speex (2007 to 2011), Steam Voice / SILK (2011 to 2016), CELT
  (2016 to about 2018) and Opus (since).

## Known gaps

Things a user is likely to notice. Each has an entry in `docs/RISKS.md` in the repository.

- **Jumps and playback (beta.72), open:**
  opening a demo partway through can stall the window for seconds in `sample` and `drawlist`; it has not been traced (B933);
  a jump to the end starts some sounds that are then refused for want of an audio source, and why the device gives too few sources has not been traced (B935);
  on `z1800`, the new player and the whole-demo timeline place one door 332 units apart at one moment (entity 259, tick 36113.90, 147.19 against 64.00 in height), and which is right is not known (B930);
  how long a far jump waits for the walk, and how much memory the walk holds, on a full match have not been measured (D284).
- **Animation and interpolation (beta.72), open:**
  the recorder's predicted entities in a point-of-view demo are interpolated from the network history at the network's time, where TF2 uses prediction's history at the predicted time (B862);
  a bone-merged follower's variables are interpolated, where TF2 interpolates none of them (B863);
  a variable whose target passes an update in the latest packet is held, where TF2 extrapolates (B866);
  a no-interpolation or teleport frame does not reset the interpolation histories (B875);
  a full packet keeps every entity it omits, where TF2 recreates them all (B877);
  a locally recorded demo's every-tick entities take the full interpolation amount, where TF2 takes one tick (B861).
- **Wireframe and the debug views (beta.70), open:**
  the other debug views (`mat_drawflat`, `mat_luxels`, `mat_normalmaps`, `mat_bumpbasis`, `mat_leafvis`, `mat_showlowresimage`) are not yet checked against TF2's cheat gate or its drawing (B806);
  a map's own `Wireframe` material would draw the textures it names, where TF2's wireframe shader reads none (B807; TF2's own wireframe material names none, so nothing differs on screen);
  the viewer's own `CTRL+w` key turns wireframe on with `sv_cheats` at 0, which TF2's cheat gate would refuse; that exemption is filed as a question for the owner (B792).
- **Sound draws (beta.70), open:**
  an impact beyond 1024 units still deals its wave, where TF2's makes no sound at all (B783);
  four sound producers seed from one range, so two of them can draw the same stream (B794);
  an impact TF2's `Impact` would refuse (a stealthed, disguised or invulnerable player, or one whose hitboxes the decal trace misses) still draws the ricochet number and can ricochet (B795);
  a stop of a patch the deck does not hold names the producer's wave, which can stop another voice playing it (B798);
  the client's own bullets carry damage type 0 rather than the weapon's bits, which is not yet worked through everywhere the bits are read (B799);
  a server impact on an entity the client does not have still sounds (B801);
  a server world impact's stand-in trace stops at grates, where TF2's clip passes them (B802).
- **Settings and the command line (beta.70), open:**
  a live `cl_detaildist` or `cl_detailfade` stays under the map's cap and survives the next level load, where TF2's overrides the cap and reverts at the next level (B800).
- **Loading (beta.70), open:**
  after the graphics device is lost, the map is read again on the window's thread, with the window not responding (B814; the largest phase of a demo switch took 13 to 18 seconds on a large map, B146; the reload itself is not timed), and the reload ends the level's sounds and state, where TF2 restores only the device (recalled, not read); a looping sound that was playing, such as a medigun heal loop, may stay silent until its next scheduled start (not traced; B819);
  a level's models reach the graphics card on the first frame after the load rather than during it, so that frame takes the load's cost (B815).
- **Faces (beta.69), open:**
  no draw writes its depth into destination alpha as TF2's main view and 3D sky do, and nothing here reads it yet, so no drawn value changes (B781);
  the shared eye target is set once a frame in our draw order, where TF2 sets it at every draw of every view (B780);
  the StatTrak module's eyes and target in a player model panel are not TF2's (B778), and the freeze panel's and spectator bar's item panels keep an eye target of their own instead of the one every face shares (B804);
  a resting worn item or corpse eases its slow face shapes in over its first frames in TF2 and shows them settled at once here (B805);
  a worn item or corpse whose model has face shapes but no face controls shows its rules' resting shape, where TF2 shows none (B809), and after a map change a model the next map replaces can keep the old model's resting face values and moved vertices (B810);
  a Teeth material's mouth values are set per draw, where TF2 leaves them in the shared material (B777).

- **Shadows (beta.63), open:**
  shadows fall on the world and on brush entities, and models take none, as in TF2 (not a gap);
  one player's shadow has been compared against live TF2 by looking (f12, viewer tick 6652); the blob, corpses and the secondary views have not.
- **Water, fog and lighting (beta.59), open:**
  ropes, the eye light and impact-particle colors use a light computation that does not check line of sight to each lamp; TF2 is inferred, not read, to check it there (B668);
  one patch of white pipes behind a glass-like grating on `cp_process_f12` reads about 34% darker than TF2's at the same exposure (149.7 against 228.0, B669);
  after a map load that switches HDR on or off, the viewer's camera-monitor target keeps the previous map's last picture where TF2 rebuilds it (B662);
  the main view's fog-colored clear for a far-clipped map is not modeled, nor the clear from inside a fogless water volume (B655);
  a prop's lights are ranked together where the engine ranks its static four and then appends the draw's (B654);
  `r_shader_srgb 1` is modeled for the height-fog color only (B656);
  a static prop's decals are missing from water reflections and refractions (B642);
  two animation divergences are filed and unmeasured (B650 and B651).
- **Decals and modulating materials (beta.58), open:**
  the interior of a scorch is 2 to 3% darker than TF2's (B641, cause not found);
  a reflection or refraction view draws every translucent run, including sort groups it should leave out (B640).
- **Animation (beta.58), open:** fourteen smaller divergences found by reading Valve's bone setup against ours, each in `docs/RISKS.md`: B614 (frame blend threshold), B615 (jiggle bones step on demo time), B616 (IK on a ragdoll, unverified), B617 (bone flex drivers not implemented), B618 (duck-jump shifts every bone, believed inert), B619 (a gesture's activity is translated on every build), B620 and B621 (frame pair and remapped-animation blend indices), B623 (a scaled model drops its lock brackets), B627 (knee direction not carried to the solve), B628 and B629 (bone-mask test and slerp at zero, unverified), B630 (lock solve clamps both weights) and B631 (autoplay IK rules share one error list).
- **A viewer load of `cp_process_f12` takes minutes (B613)**, as of beta.66 with a log line at each tenth of the decode; it is not stuck, and no single step in the decode is a dominant waste (docs/RISKS.md, B613).
- **A UI test is intermittent (B632):** `SpeedSlider_AtEachEnd_ReachesSpeedsTheButtonsCannot` failed once in the full UI suite and in 2 of 2 runs alone, and passed in the other full runs recorded; the cause is not found and the keyboard focus was in the viewer's own window each time (docs/RISKS.md, B632).

- **`demo_retimeview` has costs, and its limits are not all explained (D238).** With it on, stalls (frames where the camera does not move between
  moving frames) rise: the stuttering demo 8 to 11, the modern match 6,912 to 9,936; the extra stalls on the modern match are unexplained (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  Snaps (the camera jumping) move too: 11 to 24 on the stuttering demo, 842 to 902 on the modern match, and the remaining 60 on the modern match were not examined (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  The 13 extra on the stuttering demo are a respawn that the setting now holds across the real interval (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  The camera position can step by up to one tick of motion where it hands over to TF2's own placement (at the edge of a cut, and on the first frames of a playback or a seek that lands on a packet placed after its stamp); the size of the first was not measured (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  The modern match keeps 21.3% of frames more than 50% off their neighbors, and why is not explained (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  The view angles are not retimed (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  Use `demo_retimeview 0` for TF2's exact camera.
- **A point-of-view recorder can still be predicted standing while he runs (B604).** Left after the fix: 2,369 gaps on etf2l-12025, 23.4% of them starting inside world geometry; its installed map is not the build the demo recorded, so a newer map is the likely cause (*interpolated*, the matching build was not fetched). On the matching-map demo 1,000 remain, none inside world brushes, and static props are the next suspect (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  **An expectation, not yet observed:** a recorder an enemy has walked into may hold still for about a second until the engine's stuck check runs, as the game does.
- **A seek in a point-of-view demo costs more than a play-through frame (B602).** Recovering the recorder's movement took 14.05 ms mean and up to 85.85 ms of a seek, and 102.4 ms in one capped sample (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The fix above makes the scan look further back, so those figures are stale and probably low (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).

- **Occasional stalls of 50-190 ms remain** in play on a busy scene, with an unexplained cause (B595). On `cp_process_f12`, first person, five 60 s runs after the log writer change: 4 frames over 100 ms, all in one run (`docs/measurements/2026-10-24-d230-async-file-log.md`).
  Known so far: not JIT, not first-use builds, no longer the log; most are pose or particle time. The 8-run precache comparison was run on a loaded machine, so it does not settle them (`docs/measurements/2026-10-25-b595-part6-main-thread-reads-in-play.md`).

- **Ending the viewer with Task Manager can lose the last moment of its log**, usually about a millisecond of lines and
  at worst about 55 ms (`docs/measurements/2026-10-24-d230-async-file-log.md`). A normal close, or a crash the viewer can report, loses nothing; a crash that takes the process down without warning
  is the same as Task Manager.

- **The first twenty seconds or so of playback run slower than steady state** while the runtime optimizes the viewer's
  code. Turning that off made loading much slower and playback slower too, so it was reverted. Still open.
- **Frame rate is not yet where we want it.** On the author's f12 first-person test it is roughly 65 to 69 frames per
  second. The game itself, playing the same recording from the same player's view at the same size on the same machine, ran
  at about 190 frames per second, so the viewer is about 2.5 to 3 times slower (the author's measurement, one recording and
  one player; treat the ratio as an estimate; see `docs/measurements/2026-10-21-tf2-vs-viewer-f12.md`). This is the current
  priority.
- **A sound's first play can still stall for a few hundred milliseconds on a busy machine.** The cause of that wait
  is not yet understood; the game itself logged a blocked first sound read of about 170 ms on the same machine, so it may
  be the disk or the system and not the viewer.

- **The "no map" message is unverified** (B556, D224). When a demo's map cannot be fetched or found, the viewer
  is meant to say so in the status bar, and as of beta.66 the last status keeps the reason. No test has opened a demo
  with its map absent by each route (a failed download, a map the install lacks, the library, the command line), so on
  some route the bar may still say nothing.
- **A static prop in view animates when it has an animation**, which the game's static-prop draw never does
  (B560). This was so before beta.45.
- **The spectator HUD is nearly complete** (B546): as of beta.66 the target ID's health number and the control-point
  row are drawn; see docs/RISKS.md, B546, for what is left.
- **The heal glow beside a running patient is partly fixed** (B538, B539): the beam's arc toward the aim still
  differs from the game's, and the haze is fainter, with fewer pluses along the beam.
- **`mat_hdr_level 3` is drawn as 2** (B537).
- **Graphics options of TF2's highest-quality setups are missing** (B701 to B705), deferred by the owner until the
  viewer is faster. There is no multisampled edge smoothing (`mat_antialias`), no dynamic shadows (`r_shadows`), no
  water quality options (`r_waterforceexpensive`, `tf_water_resolution` and the rest), and no option for the richer
  bullet-impact and burning-gib effects (`cl_new_impact_effects`, `cl_burninggibs`). A number of smaller options are
  not offered either, for example `cl_detaildist` (distance of small ground clutter), the rope options, and the
  eye and face options. Texture quality and anisotropic filtering are already at their highest. The frame cost of each
  missing option is unmeasured (docs/RISKS.md B701 to B705). `cl_detaildist` is 1200, TF2's own default; the owner's capture config uses 8592
  (docs/measurements/2026-10-27-defaults-vs-max-quality.md).
- **Demo voice is mostly ported** (B549): as of beta.66 the viewer lowers other sounds while someone speaks, lists
  speakers on the HUD, draws the speaking label and reads `cl_voice_filter`. The output device resamples where the
  game does it itself, and after a seek voice resumes at the next packet. The speaking label draws after the viewmodels' translucent
  parts where the game draws it before (docs/RISKS.md, B549).
- **Some HUD materials' texture transforms, addressing modes and `$vertexcolor` are not read** (B553); the half-texel
  sampling offset is.
- **Two animated props still differ from the game's pose** (finding 80): `w_breadmonster` (cause not traced) and
  a model whose first blended animation is a single frame, which still draws one pose. No such model was found on
  f12. A pakfile that ships a particle file under a stock path is also not modeled (finding 81).
- **`snd_musicvolume` lowers music** (B545). It applies to the sounds TF2 treats as music,
  which are `#` sounds with no distance falloff, including map soundscapes. A change takes effect on music that
  is already playing. As of beta.66 the viewer also turns every other sound down while someone speaks.
- **Some outdoor details still differ in brightness from the game** (B514 is open): a band of ground changes
  brightness at some moments of the f12 demo. Players and weapons were compared with the game at one moment of
  one demo (a demoman, near tick 63600), and every difference found there was fixed except the heal glow cloud
  above. Other classes, weapons and moments were not compared.
- **Downloaded maps carry no checksum.** A fetched map is cached by name, not by checksum, so the
  checksum-named cache of D162 is not used for it (B507).

- **Very large demos cannot be opened in the viewer.** A demo left recording on an idle server for
  hours (the 1.3 GB and 2 GB specimens found so far) works in the command-line tool, but the
  viewer's timeline still needs too much memory to open them (B449, B439). A typical match now needs
  much less than before (D217: the f12 timeline is 21 times the file, down from 34).
- **The viewer needs a lot of memory.** Measured 2026-10-15 on a 58 MB six-versus-six match: about 9 GB at the
  peak while it loads (10.4 GB in 0.1.0-beta.43) and about 6.4 GB once playing. The "about 4 GB" these notes gave
  before was wrong. See *Requirements* (B433, B407, B449).
- **A truncated 2007 SourceTV schema is only completed for the one build known to truncate it**
  (build 3258). Another launch-era SourceTV demo with a cut schema would be refused with a message
  saying so (B24).
- **Some model refract materials still show the checkerboard** (B506): the 13 HL2 and test materials that use
  `$envmap` or `_rt_Camera`. `$nowritez` and `$bumptransform` are not applied on models. None of the 242 maps we
  hold places a model that uses them, so stock TF2 maps never show it; a community map might.
- **Camera monitor leftovers (B511):** the room in a mirror looks darker than in the game (not measured). The camera's `m_Resolution` is not read.
  `pd_circus` and `vsh_skirmish`, which also place a camera, were not checked.
- **Model lighting leftovers (B512):** `$selfillumfresnel` is not ported.
- **Cloak leftovers (B508):** A taunt that sets a spy's invisibility is not
  applied over the cloak. `vm_invis` is read uncapped for other players. A cloak tint can carry over to the next
  spy that shares the material. The cosmetics on a cloaked Your Eternal Reward corpse are not cloaked.
- **Rope leftovers (B478):** a holiday bulb's roll uses this project's own random stream, and the pool of 500
  light temp entities is the lights' alone here, where the game shares it with every other temp entity. A bulb
  draws its sprite's first frame only. A rope impulse or `ShakeRopes` fires at its packet's tick, and a skip
  forward fires every event it passes. `m_skybox3d.origin` is taken as the map's `sky_camera` origin, or zero
  without one.
- **Crosshair approximations (B500):** the match-summary and minigame hides are verified only on synthetic data,
  because no demo we hold contains either. The Ambassador scale follows the server's shot time, so a shot the
  game predicts ahead of the last packet appears slightly late, and in 2009 demos, whose data lacks the shot
  time, it stays at 0.75.
- **Trigger soundscape limits (B483):** the camera has no body, so a view can enter a trigger up to 24 units
  later than a player would; the Enable and Disable inputs are not recorded in a demo, so a trigger the map turns
  off mid-match is not followed.
- **Sound wave draws are approximated (B503):** the deck is dealt as the game does, and since beta.69 each sound's draws are made when it plays (B782), but the game's random stream
  cannot be reproduced, so each sound's random draw is the viewer's own.
- **Seeks are slower than before (B504):** forward seeks replay the skipped ticks, and a rewind restarts from
  the beginning, as the game does, except in a point-of-view demo whose file the viewer can show is simple (beta.53, D234). Faster rewind through checkpoints is planned.
- **Landing sounds are the recorder's only, as in the game (B172).** Three of the seven hard landings in the
  demo we measured are not predicted: the landing's command is read on the same tick as the packet that
  acknowledges it (the game's order within a tick is inferred, not confirmed). Also not ported: the landing view
  punch, landing on moving or descending ground, the grappling hook's safe-fall reset, `sv_footsteps 0` and
  Mann vs. Machine's volume rule.
- **Gesture and overlay layer animation events are not sounded** (B541).
- **Cosmetics are not drawn in first person** (B186).
- **Switching demos without restarting the viewer gets slower** (B148).
- **Demos recorded in late June 2011 were malformed by the game itself** and may not decode (B144).
- **The first-person camera's movement differs slightly from the game's** in velocity and feet yaw
  (B450).
- **One Steam Voice packet is rejected by the SILK decoder (B611).** A recording made while Steam was online has an
  80-byte Steam Voice packet that the decoder refuses with error -12; playback skips a rejected voice packet and counts
  it, so nothing stops, but that speaker is missing a frame. It is one packet in one recording; it is not known whether
  the packet or the decoder is at fault.

## Requirements

- **Windows 10 or 11, x64**, with a Direct3D 11 GPU.
- **16 GB of RAM.** A full match peaks at about 9 GB while it loads and holds about 6.4 GB while playing (measured
  2026-10-15, B433). With 8 GB the system pages heavily or the viewer runs out of memory.
- **Nothing else to install.** Both programs carry their own copy of .NET, so no runtime download is
  needed; unzip and run.
- **Your own Team Fortress 2 install**, for the viewer. Nothing from the game is included — no maps,
  models, materials or sounds — and no demos. The viewer reads them from your install (found through the Steam folder Steam records in the registry, then its library list, so Steam on another drive works; a `tf` folder you pick in the viewer, saved as `cl_game_folder`, takes over from that, `+cl_game_folder <path>` on the command line beats the saved one for a single run, and `TF2_FOLDER` beats all of them, for scripts) and, if it
  cannot find one, asks you to pick the folder, or if you cancel, plays the demo without the game's maps and models. The command-line tool needs only the demo.

## Licences

- **Tf2DemoSalvage** — MIT, `LICENSE.txt`.
- **Speex 1.2.1** (`viewer/speex.dll`) — Xiph.Org BSD-style, `licenses/SPEEX-COPYING.txt`.
- **CELT 0.11.3** (`viewer/celt.dll`) — Xiph.Org BSD-style, `licenses/CELT-COPYING.txt`.
- **SILK SDK 1.0.9** (`viewer/silk.dll`) — Skype Limited BSD-style, `licenses/SILK-LICENSE.txt`.
  Tf2DemoSalvage did not write it and does not claim to; it is included under that licence, which
  grants no patent rights.
- **libopus 1.6.1** (`viewer/runtimes/win-x64/native/opus.dll`) — Xiph.Org BSD-style,
  `licenses/OPUS-COPYING.txt`.
- **OpenAL Soft 1.23.1** (`viewer/soft_oal.dll`, from the `Silk.NET.OpenAL.Soft.Native` package) —
  LGPL 2.0 or later, `licenses/OPENAL-SOFT-COPYING.txt`; dynamically loaded and replaceable.
- **.NET runtime** (bundled in `viewer/` and `cli/`) — MIT, Microsoft.
- Other third-party packages in `viewer/` and `cli/` (Silk.NET, NLayer,
  Microsoft.Extensions.Logging) are under their own licences, published with each package on NuGet.
