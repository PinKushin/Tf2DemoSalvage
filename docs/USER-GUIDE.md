# Tf2DemoSalvage viewer: user guide

`tf2demoview` plays a Team Fortress 2 `.dem` file back in 3D, using the maps, models, materials and sounds
from your own TF2 install. It reads demos from any era, including ones the live game client can no longer
play. This guide covers the viewer. For the command-line tool (`tf2demosalvage`), see `README.md`.

The viewer is a beta. What is known to differ from the game is listed in `RELEASE-NOTES.md` under *Known gaps*.

## Requirements

- Windows 10 or 11, x64, with a Direct3D 11 GPU.
- 16 GB of RAM. The memory figures and their date are under *Requirements* and *Known gaps* in
  `RELEASE-NOTES.md`.
- Your own Team Fortress 2 install. No game files come with the viewer, and no demos.
- Nothing else to install. Unzip the release anywhere and run `viewer/tf2demoview.exe`.

## Open a demo

- **File picker:** File > Open demo (Ctrl+O). You can select several `.dem` files at once.
- **Command line:** `tf2demoview <demo.dem> [more.dem ...] [options]`. `tf2demoview --help` lists every
  option.
- **Playlist:** the **Open folder** button chooses a folder of demos, and the list at the right of the window
  shows every `.dem` in it, with subfolders, sorted by folder and then name. Nothing is copied or imported: a demo
  stays where you keep it. You can open several folders at once. Double-click a demo, or press Enter on it, to
  load it. Type in the search box above the list to narrow it by demo name or folder. A folder that cannot be
  read is skipped and written to the log. Folders named like the game's asset folders (`materials`, `models`,
  `sound`, `maps`, `cfg`, `custom`, `download`, `replay` and similar) are not searched, so you can point it at
  a TF2 install without it walking the game's files. Drag the list's left edge to make it wider or narrower; the
  viewer remembers the width.

## Find the good moments

Once a demo is open, the lower half of the list at the right shows its moments: airshots, streaks of three kills or more with no more than ten seconds
between two, medic picks with how full the ÜberCharge was, headshots, backstabs, and lives with four kills or more. Double-click one, or press Enter on
it, and the picture goes to five seconds before it, or to the spawn for a life. In a SourceTV demo it also turns to the player whose moment it is, through
their eyes if the camera was free or standing still. In a demo a player recorded the camera stays as it is, so another player's moment may be out of sight.

The box over the list chooses the kind; *Every death* lists all of them. Type a player's name or a weapon into the search box to narrow it.

What counts as an airshot is the viewer's own judgment: a rocket, grenade, sticky, arrow, flare or another shot that flies kills somebody who was off the
ground, and not swimming, for a quarter of a second or more. It cannot tell a direct hit from splash. A streak ends when its player dies, and a sentry's
kills count for its Engineer. A demo a player recorded knows only what came near them, so airshots and medic picks far away are listed as plain deaths.

If the file is not a demo, `--shot` and `--measure` exit with code 1 and print the reason on standard error.

![The View menu open over a demo](images/viewer-menu.jpg)

The window is dark. **View > Dark window** changes it to light and back, from the next start of the viewer.

**View > Sky** draws one sky on every map, for a video for example. It lists the skies of your TF2, those in its
`custom` folder too, once a demo is open. The choice is seen at once, is remembered, and is in pictures and movies.
**The map's own** goes back to the sky the demo's server used. On the command line it is `+cl_skybox sky_dustbowl_01`.
Only the sky changes: the hills beyond the walls with their fog, the light, and what metal and glass mirror stay the
map's, so some skies fit a map better than others. Water that draws its own reflection mirrors
the new sky; other water keeps the map's.

## Play, pause and seek

- **O** plays and pauses. **Home** returns to normal speed.
- `--autoplay` starts playing as soon as the demo loads.
- `--tick <n>` seeks to a tick before the first frame is drawn.
- **The playback bar** along the bottom of the window has, left to right: jump to start (`|<`), slower (`<<`),
  Play, faster (`>>`), jump to end (`>|`), a speed slider, a scrub bar and a tick readout. Drag the scrub bar to
  seek. `<<` steps the speed down, through one quarter speed and into reverse. `>>` steps it up to a maximum of
  eight times. The speed slider sets any speed in between: right of center plays forward, left plays backward,
  and the center is the slowest speed in either direction.
- There is no default key for faster, slower, single-step or jump to start or end. Use the buttons. While the
  scrub bar or the speed slider has focus, it takes the arrow keys, **Home**, **End**, **Page Up** and
  **Page Down** for itself, so **Home** moves that slider instead of resetting the speed.

A seek, a scrub, a rewind and a forward skip all land on the same picture playing to that tick would show, like
scrubbing a video file. The game's own seek can land a few ticks off its playback; the viewer's does not.

The viewer plays the demo as TF2's demo player does, reading it from the front. While you play, it takes snapshots
of its state, and a seek resumes from the nearest snapshot behind the target and plays forward from there. A
background walk reads the demo ahead of the part you have played, so that snapshots exist further on. If you jump
forward past what the walk has read, the last frame stays on the screen until the walk reaches the target, and then
the jump lands, as TF2 does while it skips. On `z1800` (57,551 ticks) a full walk took 30 to 34 seconds on the
author's machine; a jump to the end right after opening a demo waits that long. A jump to a part the walk has
already passed does not wait. While you play backwards the HUD is approximate and becomes exact on
the first frame after reverse play stops; `demo_reverse_hud_exact 1` keeps it exact on every frame.

While paused, nothing drawn moves: jiggle bones, the HUD's clock, the bloom and the water's scrolling all hold, so a
screenshot taken seconds later is the same picture.

## Cameras

![The free camera over the middle of cp_process](images/viewer-free-camera.jpg)

- **Space** switches camera mode.
- **Mouse1** and **Mouse2** select the next and previous player. As in TF2, this is any key whose whole binding is
  exactly `+attack` or `+attack2` (`+jump` switches camera mode); a key bound to anything longer, or an alias, only sets the button.
- **Ctrl+E** is first person. **Ctrl+B** is third person, the chase camera. **Ctrl+G** is the free camera. **Ctrl+R** resets the camera.
- **W, A, S, D** fly the free camera. **`'`** moves it up and **`/`** moves it down. **Shift** slows it.
- **Tab** shows the scoreboard while held.
- Start options: `--first-person`, `--third-person`, `--spectate <who>` (a name, a Steam id, a user id or an
  entity index), `--look <x> <y>` and `--zoom <factor>` for the overhead camera.

**A point-of-view (POV) demo has no free camera and no third-person view.** You always see what the recorder
saw: first person while they were alive, and whatever they were watching while they were dead or spectating.
While they taunt, are stunned, have lost the round or are under a Halloween spell the view slides out behind them, as in
TF2; `tf_taunt_first_person 1` keeps it in their eyes.
`--spectate` is ignored on a POV demo. The viewer does this on purpose, as TF2 does (`docs/DECISIONS.md` D128).
A SourceTV demo keeps the free camera. So does a demo recorded by a player watching through a SourceTV relay (the PC
Gamer 2008 tournament demos): TF2 plays it as SourceTV, because the server info says so, and so does the viewer.

**Names and outlines through walls.** In a SourceTV demo every player and building has a name and a health bar over it, walls or no walls, but for
the player you watch; a dead recorder has them over his own team. `tf_spec_xray_disable 1` in your config turns them off.
`replay_rendersetting_renderglow 1` adds TF2's colored outlines, round players, buildings, the payload cart, the flag and weapons the recorder can pick up; it is off by default, as in TF2.

**Field of view.** A demo is watched at 90 degrees, and a Sniper's scope zooms in when you look through his eyes. `demo_fov_override 90` (or any number from 10 to 90) keeps one
view through the scope too; `demo_fov_override 0` is TF2's default, the recorded player's own.

**Damage numbers and hit sounds.** In a demo a player recorded, the damage they do rises over whom they hit. Your TF2 config decides, as in the game:
`hud_combattext 0` turns the numbers off, `tf_dingalingaling 0` the sound of each hit and `tf_dingalingaling_lasthit 0` that of each kill; both are on
unless your config says otherwise, as in TF2 since December 2026, and so are a Medic's automatic callers (`hud_medicautocallers 0`) and the bell of a
fully charged sniper rifle (`tf_sniper_fullcharge_bell 0`). A
SourceTV demo has neither, as in TF2.

**Menus and hints.** In a demo a player recorded, an Engineer's build and demolish menus and a Spy's disguises come up as he takes the tool out, and a
server's hints and menus stand where TF2 has them. Where one names a key, it is yours and not the recorder's. `cl_hudhint_sound 0` silences the hints and
`tf_simple_disguise_menu 1` gives the disguises TF2's shorter keys. The card that says what the team has to do is left out on a map you have played more
than fifteen times yourself, by the count TF2 keeps in `tf/media/viewed.res`.

**Marks in the world.** Over a dropped flag, briefcase or bottle hangs the ring that empties until it goes home. Pass Time has its marks round the ball,
over teammates behind walls and where a throw will land. In a demo a Medic recorded, a sign round the middle of the screen points to whoever calls for him
out of his sight.

**Game modes.** The objective panels follow the mode, as in TF2: capture the flag, control points, payload and payload race, arena, Pass Time, Special
Delivery, Robot Destruction, Player Destruction, Versus Saxton Hale and Mann vs. Machine.

**The chat.** Beside what players say it tells who joins and leaves, changes team, finds an item or earns an achievement, and which server settings
change. TF2's `cl_chatfilters` picks among them, and the voice menu's lines ("(Voice) name: MEDIC!") stand there too.

## Use your own TF2 config

A real TF2 config works as is: `config.cfg`, `autoexec.cfg`, or a mastercomfig-style `.vpk`. Your key
bindings are used as they are. The viewer uses Source's own names for keys (`SPACE`, `CTRL`,
`MOUSE1`) and for actions (`+forward`, `+jump`, `+moveup`). It ignores every command it does not implement,
so a long config does no harm (`docs/DECISIONS.md` D69).

Without a config, the defaults apply. A bind in your config replaces the default for that action. A key you
`unbind` keeps its default. The defaults are:

| Key | Action (Source's name) |
|---|---|
| `SPACE` | `+jump`: switch camera mode |
| `MOUSE1`, `MOUSE2` | `+attack`, `+attack2`: next and previous player |
| `CTRL+e`, `CTRL+b` | `firstperson`, `thirdperson` (`spec_mode 4` and `spec_mode 5` do the same) |
| `CTRL+g` | `spec_mode 7`: the free camera |
| (none; bind it) | `spec_mode 3`: the camera stays where it is and turns to the player you follow (SourceTV demos) |
| (none; bind it) | `spec_player gummo`: follow the player with that in his name; a Steam ID, or `#` and a user ID, works too (SourceTV demos) |
| `CTRL+r` | `resetcamera` |
| `w`, `s`, `a`, `d` | `+forward`, `+back`, `+moveleft`, `+moveright` |
| `'`, `/` | `+moveup`, `+movedown` |
| `SHIFT` | `+speed`: slows the free camera |
| `TAB` | `+showscores` |
| `o` | `demo_togglepause`: play and pause |
| `HOME` | `resetspeed`: normal speed, forward |
| `CTRL+o` | `opendemo` |
| `F11` | `togglefullscreen` |
| `F5` | `screenshot` |
| `F8` | `cl_showfps` |
| `CTRL+p` | `cl_showpos` |
| `F9` | `mat_surfacecolours` |
| `F3`, `F4` | `mat_normalmaps`, `mat_bumpbasis` |
| `CTRL+w`, `CTRL+f`, `CTRL+x` | `mat_wireframe`, `mat_drawflat`, `mat_luxels` |
| `CTRL+l`, `CTRL+t` | `mat_leafvis`, `mat_showlowresimage` |
| `CTRL+0`, `CTRL+1`, `CTRL+2` | `mat_fullbright 0`, `mat_fullbright 1`, `mat_fullbright 2` |

**Where the viewer looks for your config.** It reads `cfg/config_default.cfg`, then `cfg/config.cfg`, then
`cfg/autoexec.cfg`, in that order, so each overrides the one before it. The viewer's own saved settings (what you
choose in its menus) take `config.cfg`'s place: a setting the viewer has, in `config.cfg` or `config_default.cfg`,
keeps the viewer's value (the one you saved, or its default), while your `autoexec.cfg` and then the command line win
over both, as in TF2. A `config.cfg` dropped into the viewer's own `custom` folder counts as `config.cfg` too; put the
settings you want applied in an `autoexec.cfg` there. Binds and aliases
come from every file. It looks in your TF2 `tf` folder,
including a `.vpk` under `tf/custom` that holds those files, as mastercomfig ships. It also looks in a `custom`
folder beside `tf2demoview.exe`, which is searched first. There you can use the same `cfg/` layout, or drop a
`config.cfg` or `autoexec.cfg` straight into `custom`. A file that is missing is normal. If none is found, the
built-in bindings apply. The log lists the files read and each bind it applied.

A config's `exec` runs the named file from the same places (`exec comfig/comfig` reads `cfg/comfig/comfig.cfg`), so a
config split across files, as mastercomfig's is, runs whole. Aliases work from a config line, a key and another alias
alike, as in TF2.

`wait` works as in TF2: the commands after it in the same line, bind or alias wait one console run (`wait 3`, three),
and the console runs once a frame, plus once for each tick of a playing demo. A demo whose server set
`sv_allow_wait_command 0` turns `wait` off, as joining that server would. A command `wait` put off runs at its tick,
a one-shot such as `wait; screenshot` in a config included. The console holds 8192 bytes of commands
waiting to run, as TF2's does: text that does not fit is refused with `Cbuf_AddText: buffer overflow`, with the rest of
its line.

Config text is read as TF2 reads it. A line is split into words by bytes, so a word ends at any byte of 0x80 or
more. A number reads as C's `atof` reads it: `0x10` is 16, a word where a number belongs is 0, and `name 1 2` sets
the value `1 2`. `bind <key> "<command>"` binds, and a command with spaces goes in quotes; `bind <key>` alone shows
the current bind. `unbind <key>` empties a binding, and `unbindall` keeps `ESCAPE` and the console key. `ESCAPE` always
stays `cancelselect`. A config that starts with a UTF-8 byte order mark still works: the viewer removes the mark, where
TF2 would fail the first line (`docs/ABOVE-VALVE.md`). Key names are TF2's, matched ignoring case: a name TF2 does not
know prints `"<name>" isn't a valid key` and binds nothing. The keypad is `KP_INS` … `KP_PGUP`, `KP_SLASH`,
`KP_MULTIPLY`, `KP_MINUS`, `KP_PLUS` and `KP_DEL`; the punctuation keys are their characters (`,` `.` `-` `=` `\` `` ` ``
`[` `]` `'` `/`), except `;`, which is `SEMICOLON`; Escape is `ESCAPE`. The viewer also takes a chord such as `CTRL+e`, which TF2 has no name for (`docs/ABOVE-VALVE.md`).

Any key can run any of the viewer's actions, a bare letter included, and `demo_togglepause` can be bound. The keys the
menus and the HUD show follow binds and aliases made while the viewer runs. Escape, bound or not, leaves full screen,
and so does Shift+Escape.

A command the viewer does not implement is ignored. A key you bind to such a command keeps the viewer's own default
action for that key, unless your config gives that action another key.

You can run a console command for one run only, as on TF2's launch line: `tf2demoview <demo> +fps_max 0`,
`+exec my.cfg` or `+toggle cl_showfps`. It runs after your configs. As in TF2, a `+command` takes the one argument
after it as its value, and none when that argument starts with `+` or `-`: `+mat_picmip -1` sets nothing. To set a
cvar to a negative value, use `--set <cvar> <value>`, which takes the value whole. The viewer's one-shot actions
(`+screenshot`, `+togglefullscreen` and the like) run once the window is up, before the demo opens; `+opendemo` is
skipped on a `--shot` or `--measure` run, where its dialog would wait for nobody. A `-flag` the viewer does not know is
ignored with a warning, and, as in TF2, so is the argument after it unless that starts with `+` or `-`, is a `.dem`, or
is the path of an existing folder (written in full, or with a `\` or `/` in it): `-threads 4 a.dem` opens `a.dem`, and
so does `-novid a.dem`; `-novid C:\demos` opens the folder, while `-game tf` drops `tf` as TF2 does. `-h` is such a
flag, TF2's window height, so `-w 1920 -h 1080 a.dem` opens `a.dem`; `--help`, `-?` and `/?` show the help. The
viewer's own switches that take no value, such as `--autoplay`, keep the word after them: `--autoplay demos` keeps
`demos` as a path, where `-novid demos` drops it.

**Cheat cvars need `sv_cheats 1`, as in TF2.** A cvar TF2 marks as a cheat (`cl_drawhud`, `mat_fullbright`,
`mat_wireframe`, `r_screenfademinsize` and others) is refused from a config, the console or the command line while
`sv_cheats` is `0`, and the log shows TF2's own line: *Can't use cheat cvar … in multiplayer, unless the server has
sv_cheats set to 1.* Set `sv_cheats 1` first, for example `tf2demoview <demo> +sv_cheats 1 +cl_drawhud 0`; the other way round
`cl_drawhud` is refused. A demo whose server ran with cheats turns `sv_cheats` on by itself once it plays. As in TF2, the command line's cheat
cvars run after your configs, so an `sv_cheats 1` in your `autoexec.cfg` also lets a `+cl_drawhud 0` on the command line
through. A server-side cheat such as `cl_forwardspeed` is refused unless the command line's own `+sv_cheats 1` comes
first, and even then the viewer keeps the demo's own value. Setting
`sv_cheats` back to `0` returns every client cheat cvar to its default, wherever it was set (a server-side one already
has the demo's value). `--like` turns `sv_cheats` on before a shot's cheats whenever its file holds a client cheat cvar, so the value it was
taken with (a TF2 golden's `cl_drawhud 0`, or one the viewer's menu set) is in effect again; a server-side one keeps the
demo's value. The viewer's own keys (`CTRL+0`,
`CTRL+1`, `CTRL+2`, `CTRL+w`) and its menus still work without it, and a value in the viewer's own `settings.cfg` is kept
between runs as the menus' choices are.

A cvar's name is found in any case, as at TF2's console: `CL_SHOWFPS 1` in a config, a bind or the console sets
`cl_showfps`, and `+DEMO_TIMESCALE 8` on the command line works like the lower-case one.

`mat_queue_mode` picks which thread draws each frame, as TF2's own setting of that name does. The default, `-1`, is
TF2's: on a machine with two or more physical CPU cores the viewer draws on a second thread (mode `2`), and on one core
it draws on the main thread (mode `0`). On the author's recording the second thread made frames about 14% faster. To go
back to drawing on the main thread, put `mat_queue_mode 0` in `settings.cfg`, or for one run use
`tf2demoview <demo> +mat_queue_mode 0`. Screenshots wait for the second thread to finish its frame.

`r_threaded_particles` steps the particle effects on several threads (your physical cores minus one), as TF2's setting of
that name does. The default is `1` and the picture is the same either way. To use one thread, put
`r_threaded_particles 0` in `settings.cfg`, or for one run use `tf2demoview <demo> +r_threaded_particles 0`. The particle
step got cheaper by 0.07 to 0.09 ms a frame on the author's recording; a faster whole frame is not established
(`docs/measurements/2026-10-26-threaded-particles-and-sun.md`).

`cl_threaded_bone_setup` poses the skeletons the frame is about to draw on the worker threads before the draw, like TF2's
setting of that name. The default is `1`, which is this viewer's choice: TF2 ships it at `0`. The picture is the same
either way. To turn it off, put `cl_threaded_bone_setup 0` in `settings.cfg`, or for one run use
`tf2demoview <demo> +cl_threaded_bone_setup 0`. In a team fight on the author's recording the pose step got cheaper by
0.3 to 0.7 ms a frame and the frame rate rose 3 to 15% (`docs/measurements/2026-11-06-detail-sprites-visible-leaves.md`).

`r_shadowrendertotexture` draws the shaped shadows of players, buildings, projectiles and dropped items on the map's
floors, walls and displacement terrain, as TF2 does with the same setting. The default is `1`. The map's `shadow_control`
entity sets the direction, color and length, as in TF2. `r_shadowrendertotexture 0` does not turn the shadows off: as in
TF2, every shadow becomes the simple round blob, cast straight down. `r_shadows 0` turns every shadow off, blob and shape
alike, as in TF2; the default is `1`. Put it in `settings.cfg`, or for one run use
`tf2demoview <demo> +r_shadowrendertotexture 0`. They cost about 0.7 ms a frame in a busy fight. Shadows also fall on
doors, platforms and other moving brush pieces; props such as crates and barrels take none, as in TF2.

Past a limit, or when the shadow texture has no room left, a shadow becomes TF2's soft round blob instead of
disappearing. `r_shadowmaxrendered` sets that limit per view; the default is `32`, as in TF2. `cl_blobbyshadows 1` makes
players cast the blob from their collision box, straight down; the default is `0`. Both are read from your TF2 config,
or from `settings.cfg`, or for one run from the command line (`tf2demoview <demo> +r_shadowmaxrendered 160`).

`mat_phong` and `mat_bumpmap` turn off two of TF2's model and surface effects, as TF2's settings of those names do. The
default for both is `1`. `mat_phong 0` removes the shiny highlight and rim light from players, weapons and props.
`mat_bumpmap 0` stops drawing bump maps (the fine surface detail on walls, floors and models) and also removes the
highlight and rim light from models; TF2's own `low.cfg` sets it. Some models then show their reflections differently,
as they do in TF2. Both are read from your TF2 config, or from `settings.cfg`, or for one run from the command line
(`tf2demoview <demo> +mat_bumpmap 0`).

`mat_specular 0`, also the **Reflections** item in the menu, turns off the cubemap reflections the way TF2's setting of
that name does: on walls, floors and models that have a base texture. As in TF2, some reflections stay: 686 of
TF2's cosmetic and weapon materials (counted on the November 2026 game files) keep theirs while `mat_phong` is on, and so do water, glass and eyes and the few
reflective surfaces with no base texture. The default is `1`.

`r_glint_procedural` and `r_glint_alwaysdraw` are read from your config or the command line, like TF2's cvars of those
names, and a change while a demo plays takes effect. They control the glint on a model whose eye material uses the Eyes
shader; no TF2 model does, so they change nothing on TF2's players. `r_glint_procedural 1` selects the glint TF2
makes on the CPU with that setting, instead of the one TF2 renders on the GPU (the viewer computes both on
the CPU), and `r_glint_alwaysdraw 1` draws it on every eye however small on screen
(TF2 skips an eye under 20 pixels wide). Both default to `0`.

`mat_wireframe`, also the **Wireframe** item in the menu and the `CTRL+w` key, shows triangle edges, as TF2 does.

- **Players, weapons and props** draw as the studio render's own wireframe material: flat cyan edges, unlit, with no
  fog and no depth test, so their edges show through walls.
- **A model forced to another material**, such as a gold corpse, keeps that material and draws solid.
- **The map's walls, floors and doors** draw normally, with pink edges drawn over them that also show through walls.
- **Displacement terrain** draws as white edges only.
- **Bullet holes and other decals on the map** draw as yellow edges. Decals on players and props keep their own look,
  as in TF2.

`mat_wireframe 2` draws the map's edges green, and only where the surface itself is in view. Models stay cyan and show
through walls, as in TF2. `mat_wireframe 3` draws pink outlines of each of the map's faces, without the lines that split a
face into triangles. Set from your config, a bind or the command line, `mat_wireframe` needs `sv_cheats 1` (above). The menu item
and `CTRL+w` do not.

`r_3dsky`, `cl_detaildist` and `cl_detailfade` take effect the moment they are set, from your config, the console, an
exec'd cfg or a key, as do `r_lightmap_bicubic`, `mat_filterlightmaps`, `mat_disable_bloom`, `r_shader_srgb`, `cl_drawmonitors`,
`mat_colorcorrection` (a map's own coloring of the picture; `0` turns it off), `mat_picmip`, `mat_force_tonemap_scale` and `cl_drawhud`. Before, a set made while a demo played changed nothing until the next load.
A live `cl_detaildist` or `cl_detailfade` stays under a map's own detail cap and lasts until the next level load, where
TF2's overrides the cap and reverts at the next level (B800).

`mat_picmip` sets how sharp textures are near by, from `-10` to `4`, as in TF2: each step up halves them, and below 0 those that ask to
be shown smaller than they are get their size back, save 67 of TF2's own that `-10` leaves at half. A config that has it is followed; keep it in your TF2 config, since the
viewer's own `settings.cfg` is written anew without it. With nothing said, every texture is at its full size here, where TF2's own default is `0`. Changing it while a demo plays reloads the textures at once, which takes a moment. On the command line write
`+exec` with a file that has it for a value below 0: `+mat_picmip -1` sets nothing, in TF2 neither.

Sound settings are read from your TF2 config, or from `settings.cfg`, or for one run from the command line
(`tf2demoview <demo> +cl_voice_filter bob`). `snd_surround_speakers` defaults to `-1`, TF2's headphone panning; `2`
pans as two speakers. `cl_voice_filter` drops demo voice from any speaker whose name does not contain the text (the
match is case-sensitive, as in TF2); the default is empty, which plays everyone. While anyone speaks the viewer turns
every other sound down, as TF2 does, and the HUD lists who is speaking. `voice_steal` (default `2`) chooses which busy
channel a new sound takes once the 64 dynamic channels are full, and `snd_delay_sound_shift` (default `0.01`) is added
to the delay of a sound the server timed.

Every sound plays at the level TF2's own mix gives its kind (`scripts/soundmixers.txt`, read through your TF2 install and its
`custom` folder), and during the recorder's freeze cam almost everything goes quiet, as in TF2. A voice line turns some of the
map's ambience down; `snd_disable_mixer_duck 1` stops that. `snd_soundmixer`, typed or bound
while a demo plays, chooses the mix until the demo chooses its own again (a new soundscape, a freeze cam) or you seek back, as in TF2.
In a config it changes nothing, since TF2 resets it as a demo starts.

Sound follows Windows' default output: pull your headphones out, plug them in or choose another output while a demo plays, and within
about two seconds it goes on there. A viewer started with no output at all stays silent until it is opened again.

Sounds fall off with distance as TF2's do, and a wall between you and a sound turns it down, by up to 8 dB.

Nearly every sound also goes through the echo of the room you stand in, as in TF2. The viewer measures the room around you and
builds its echo from the presets in your own TF2 (`scripts/dsp_presets.txt`, a `custom` folder's first), so a tunnel, a yard and
a closet sound different. Under water everything is muffled. These settings are read from your config, under TF2's names:

- `dsp_enhance_stereo 1` (default `0`; mastercomfig turns it on) delays the echo in each ear by how far the wall on that side is.
- `dsp_slow_cpu 1` turns the echo of rooms off and keeps the water; `dsp_off 1` turns off both, and is a cheat (above).
- `dsp_volume` (default `1`) is how loud the echo is, and `dsp_room` (or `room_type`, its older name) which one you hear, until the
  map's next soundscape sets both.
- `dsp_water` (default `14`) and `dsp_spatial` (default `40`) choose the presets used under water and by `dsp_enhance_stereo`.
  `dsp_player` (default `0`, none) puts one over everything but music.

A demo a player recorded sets most of these itself as it begins, to what that player had, and TF2 obeys it. The viewer does the
same: such a demo has no underwater effect here and ignores `dsp_enhance_stereo`. That is how TF2's program file reads; nobody has
put a TF2 under water in such a demo to check. What you type while it plays still counts, and closing the demo puts your own
settings back. Without a TF2 to read `dsp_presets.txt` from, there is no echo.

The viewer prepares sound about a tenth of a second ahead, as TF2 does (`snd_mixahead`, default `0.1`), but on a thread of its own, so a
picture that takes longer does not interrupt it. Only where the whole program stands still for longer is there a short gap. TF2 has that thread too and leaves it off; `snd_mix_async 0` does the same here, and a long
frame can then leave a short gap. A demo goes on playing, and sounding, while you drag or resize the window, open the menu of its title bar
or have a file dialog open.

Dead bodies and gibs cast shadows. An entity the server marks as casting or receiving no shadow (`EF_NOSHADOW`,
`EF_NORECEIVESHADOW`) does neither. Shadows fade with an entity's fade or cloak, sentries and other animated props are
redrawn as they animate, and the Halloween bosses switch between the blob and a full shadow by distance, as in TF2.
Shadows are worked out separately for the main view, the monitor (camera screen), the 3D skybox and water reflections, as
in TF2.

Each of those views also draws its own models, particles, sprites, ropes, detail props and translucent surfaces, and a map
with several active camera screens draws every one. Entities fade by their size on screen as well as by distance, as in
TF2; `r_screenfademinsize` and `r_screenfademaxsize` are read from your config, and as cheat cvars they need `sv_cheats 1`
(above). A texture or material that cannot be found draws as TF2's magenta-and-black error texture.

`demo_retimeview` smooths the first-person camera of a point-of-view demo recorded over a jittery connection. TF2 spreads
the camera's position along the time each packet reached the recording client, which is uneven on such a connection; with
this setting the viewer spreads position and aim evenly over the recorder's own commands instead, which is
[kindredtf's idea](https://github.com/kindredtf/tf2-pov-demo-fix). The default is `1`. For TF2's exact camera, put
`demo_retimeview 0` in `settings.cfg`, or for one run use `tf2demoview <demo> +demo_retimeview 0`. In one modern match the
camera stands still in the middle of a move in 8.4% of frames in TF2's playback and in 0.2% here (B1401 in `docs/RISKS.md`). A SourceTV demo is
unchanged by it.

`demo_reverse_hud_exact` decides the HUD while the demo plays backwards. By default (`0`) the HUD is approximate while
reverse play runs, so it stays as fast as playing forwards: the kill feed is empty and the spectator item panel is not
replayed. The first frame after reverse play stops (paused, played forwards, or a seek) rebuilds the HUD exactly, as a seek
does. `demo_reverse_hud_exact 1` rebuilds it exactly on every reverse frame, at about 28 to 56 ms a frame on the demos
measured (`docs/measurements/2026-12-02-b876-fix17.md`).

Opening a map takes about half a second longer than in the last release, because the viewer now builds every static
prop's lighting at load, as TF2 does, so that none is built while the demo plays
(`docs/measurements/2026-10-27-static-prop-handle-at-load.md`).

`--hud <folder or .vpk>` draws a HUD laid out as in `tf/custom`. Without it the viewer draws TF2's stock HUD.
A picture that works something out by its material, such as a HUD speedometer, works. One that shows the keys held stays empty, since a
demo does not play the commands of the recorder's config (B901).

## Take a screenshot

- Press **F5**. Files go to the folder named by `cl_screenshot_folder` in `settings.cfg`.
- `--shot <path>` saves one frame to `<path>` and exits. `--tick <n>` picks the moment.
- **The companion file.** `--shot out.png` also writes `out.png.json` beside the picture. It records the demo's
  file name and sha256, the map, the tick, the camera, the view size, the settings that differ from their
  defaults, the build and the command line (file names only), so you can rebuild the capture later. The
  screenshot key writes a companion only in a Debug build, so a release build's key writes just the picture.
  Deleting a screenshot from the viewer's tidy-up deletes its companion too.
- **Reproduce a TF2 capture.** `--like <shot.png.json>` takes the tick, camera, view size and console variables
  from the companion file of a TF2-side capture, and its demo too, from the file's folder, when you name none.
  A `--tick` or `+cvar` you pass still wins; the camera and view-size environment variables do not. If the demo
  you open is not the one the file names (different sha256), the viewer warns and still shoots. A file with a
  bad camera, or one whose demo is a path rather than a file name, is refused with the reason.

## Export a clip for a video editor

The viewer writes one AVI file with the pictures and the sound, uncompressed, so nothing is lost. Files go to the
screenshot folder. `ffmpeg` and Windows' own video readers open it. No video editor has been tried yet; if yours does
not open it, `ffmpeg` can convert it, or record the pictures and the WAV as below.

- **From the menu:** *View > Start or stop recording a movie*. Choose it once to start and again to stop. Each
  movie gets a folder of its own, 60 frames a second, and the status line says where.
- **From the command line:** `tf2demoview <demo> --movie clip 61000 61600 +host_framerate 60 -w 1920 -h 1080`
  records from tick 61000 to tick 61600 at 60 frames a second to `clip.avi` and exits. A demo runs at about 66.7
  ticks a second. Add `--first-person --spectate <name>` for a player's view.
- **From a key:** bind `startmovie` and `endmovie`, for example `bind F6 "startmovie clip avi"` and
  `bind F7 endmovie`. `host_framerate` is the frames a second; at 0, its default, a movie has 30.
- **As TF2 writes it:** `startmovie clip` with no `avi`, or `raw` after `--movie`'s last tick, gives one picture per
  frame, `clip0000.tga`, `clip0001.tga` and so on, and `clip.WAV`. In your editor, import the first picture as an
  image sequence at the same frame rate and lay the sound under it from the same start.
- **Every frame is drawn, however long it takes**, so a slow computer still makes a smooth clip. The demo looks
  slower or faster than real time while it records, and the speakers are silent.
- **It needs disk space**, the same for one file as for pictures. A minute at 60 frames a second is about 22 GB at
  1920 by 1080 and 10 GB at 1280 by 720; at 30 it is half that. The status line and the log say what a movie will take
  and what the disk has free as it begins, a network folder's too when it tells. When the disk is nearly full the movie
  ends by itself, with a file that still opens.
- **One AVI holds about 2.3 hours** of 1920 by 1080 at 60 frames a second, or 3.5 of 1280 by 720, by calculation. The
  movie ends by itself there too, and says so. Pictures and a WAV have no such end.
- **59.94, 29.97 and 23.976** frames a second are written as the broadcast rates they stand for (60000/1001 and so on),
  so an editor can match them.
- **If the viewer or the computer stops half way**, the AVI should still open and lack only its last second. After a
  power cut it may lack more.
- A name already used is refused rather than written over. `volume` scales the sound in the file, as in TF2.
- While a movie records, its pictures keep the size they began at however you resize the window, and the screenshot
  key takes nothing, since every frame is saved already.
- `--movie` runs alone: `--shot`, `--measure` and `--tick` beside it are ignored, with a warning. It exits with 1 and
  the reason when it cannot record what you asked, or when the demo or the disk ends before your last tick.
- A `startmovie` in a config the viewer reads as it starts, such as `autoexec.cfg`, is not run, so a config from
  somebody else cannot fill your disk. Put it on a key or on the command line.

`jpg` is not written yet. `--movie` begins playing four seconds before its first tick, so a sound already going is in
the file from its first frame.

## Where logs and settings live

- **Settings:** `%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`, in TF2's own config syntax. Lines the viewer
  does not know are ignored.
- **Logs:** one per run in `%LOCALAPPDATA%\Tf2DemoSalvage`, named `viewer-<date>-<time>-<process id>.log`.
  The newest 50 are kept. The log is buffered, so a viewer that is still running may not have written
  everything yet.
- **Downloaded maps:** `%LOCALAPPDATA%\Tf2DemoSalvage\maps`.

To report a bug, send the newest log, the demo's file name (and the demo, if you can), and what you did and
saw.

## Known limits

The full list is `RELEASE-NOTES.md`, *Known gaps*. Read it before you report something as broken. Two limits
affect every user:

- The viewer needs a lot of memory: a full match used 4.4 GB of RAM and reserved 6.8 GB. See *Requirements* in the release notes.
- Demos from a server left recording for hours could not be opened in beta.71's viewer, though the command-line tool
  reads them. They have not been tried on the current player.
- A first jump into a part of the demo the viewer has not read yet freezes the last frame until it has, as TF2's
  does.
- A map's rain is not drawn (no map of TF2's own has any). Its dust, smoke, steam, snow and wind are.
- Some options of TF2's highest-quality setups are missing: edge smoothing (`mat_antialias`),
  the flashlight's shadows, water quality options and a few effect options (B701 to B705). They are planned for after the viewer is faster.

## Troubleshooting

**The viewer asks for a folder at startup.** It could not find TF2. It looks where Steam records itself, then
reads Steam's library list for the library that holds TF2. Choose your `tf` folder. File > TF2 folder
changes it later. For one run only, start with `+cl_game_folder <path>`. The folder is yours to provide: the
viewer ships no game files.

**I cancelled the folder picker, and now it does not ask.** That is `cl_game_folder_ask 0`. The demo still
plays, without the game's maps and models. File > TF2 folder sets the folder.

**An old demo shows a red ERROR sign.** The demo names a model that TF2 no longer has; TF2 shows the same sign.
If you have an old copy of TF2, choose its `tf` folder with File > Old TF2 folder for old demos, then restart the
viewer: such a model is then read from there. Choose the menu item again to stop using it. The copy must have a
`models` folder or files ending in `_dir.vpk`; one with `.gcf` files has to be unpacked first. The viewer does not download one.
Other people have put old copies of TF2 on archive.org, and these have the folders the viewer needs:

- [version 3862, June 2009](https://archive.org/details/team-fortress-2-3862), a 3.9 GB download
- [version 1.0.9.5, 2010](https://archive.org/details/team-fortress-2-v-1.0.9.5.7z_20251228), 1.8 GB
- [version 1.1.0.0, July 2010](https://archive.org/details/tf-2-1.1.0.0-19-jul-2010), 3 GB

They are not ours and not Valve's own downloads. Unpack one into a folder of its own, outside your TF2 install, and do not start any program in
it: the viewer only reads its models, and some of these copies come with a changed Steam program.

**The status bar says *this file is damaged*.** The file breaks off, or holds something that is no part of a demo, well before the end it states. The
viewer plays up to that place and ends there, as TF2 does. Another copy of the file may be whole. If it says *this file could not be read*, nothing plays,
and the log says why.

**The status bar says *mended*.** The file is damaged in a way the viewer can put right: two servers recorded into it at once, so that a few bytes near its
start are lost or doubled, or one recording breaks off in the middle of the file and the other goes on. It plays whole, one behind the other. A lost byte is stood in for, so a few of the
game's own names may have a wrong letter, and the list of players is left out, since it is the other server's: whoever joined after the recording began has his name, and one who was there before is *Unknown* and a number.
If you have the match's server log (its lines begin `L 08/25/2012 - 20:18:10:`), put it beside the demo under the demo's name, `match.log` for `match.dem`, and open the demo again: it names them. The viewer knows the match by its kills, so a log of another one names nobody, and part of the right one is enough.
Where the second recording goes on, its beginning is lost, so a few things are not known until they change: for the first moments a player can have the wrong class or weapon, and the match clock can be missing. File > Save mended copy writes
the mended demo to a new file, which other programs can read up to where the second recording goes on; from there most will stop, since they do not work out what the viewer does. The damaged file is never changed.

If it says *it was recorded 8 ticks at a time*, nothing in the demo is lost: some servers let SourceTV write only every so often, and TF2 then plays it in jerks. The viewer plays it evenly, and so does TF2 with the copy that File > Save mended
copy writes.

If it says *1 tick of it lost where more was said at once than it had room for*, the game was paused and so much was typed that SourceTV had no room left for the moment after it, and every later one goes by that. The viewer plays on
without that one tick. It works out what appeared in it; whether TF2 plays the mended copy is not known.

If it says *the starting state of … kinds of weapon was not in it and was made anew*, a SourceTV recording lacks what those weapons were as it began, and TF2 quits on such a demo. The viewer works it out from the demo's other weapons, so
their owners have them again, each as the ordinary weapon of its kind. Whether a mended copy of such a demo plays in TF2 is not known: today's TF2 plays no demo from before July 2023 at all.

**The map is missing.** If your install lacks the map, the viewer downloads it to
`%LOCALAPPDATA%\Tf2DemoSalvage\maps`. It also downloads the older version of a map when your demo was recorded on
one, and keeps the versions side by side. If that version cannot be found, the one you have is drawn and the status bar
says *This demo was recorded on another version of ...*; walls and doors may then not match the players.
If you open another demo while a map is downloading, the download carries on, so that map is ready the next time.

*Who is contacted.* Only when the map is not already here in the demo's version, and in this order: the download server named
in the demo, `fastdl.serveme.tf`, and, for the few versions this project keeps, `archive.org` and `github.com`. Like any web
server, each sees your IP address and which map was asked for; the first was chosen by whoever ran the server the demo was
recorded on. A server that does not have the version is not asked for it again for a week, and one that did not answer is
left alone for a day; a download that broke off is tried again the next time you open the demo. To ask them all again now,
delete the folder `%LOCALAPPDATA%\Tf2DemoSalvage\maps\asked`.

If no map can be
had, the demo still opens, the world is not drawn, and the status bar says why (`Map <name> is not installed`,
or the reason the download failed). TF2 itself refuses such a demo. The status-bar message is unverified on
every route that can end without a map (B556, `RELEASE-NOTES.md` *Known gaps*), so a silent bar does not prove
the map loaded. If the viewer found no TF2 install at all, the status bar says that instead:
maps and models cannot be loaded, the demo still plays, and a map in the viewer's own maps folder is still used.
If the map file is there but cannot be read, the status bar says `Map <name> could not be read` and why.

**A demo will not open.** A file that is not a demo exits with the reason on standard error when you use
`--shot` or `--measure`. Demos recorded in late June 2011 were malformed by the game itself and may not decode.
Send the log.
