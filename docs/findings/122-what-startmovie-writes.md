# 122. What `startmovie` writes

Read 2026-12-24 for the raw video export (D297), from `engine.dll` x64, build 1007, by decompiling. The console's half is not
in the published source. *Read* unless marked.

## The command (`FUN_180091460`)

`startmovie <name> [types...]`. With no name it prints its usage; while one records it says `Already recording movie!`.

| word | flag | writes |
|---|---|---|
| none given | 5 | TGAs and a WAV, the default |
| `raw` | 5 | the same, asked for |
| `tga` | 1 | the pictures alone |
| `wav` | 4 | the sound alone |
| `jpg`, `jpeg` | 0x10, and 1 is taken off | JPEGs in place of TGAs |
| `jpeg_quality <n>` | | 1 to 100, 50 when unsaid |
| `h264` | 10 | one QuickTime file, which needs QuickTime installed |
| `avi`, `webm` | | refused, each with its own warning |

The words are read in order and their flags added; `jpg` takes `tga`'s off, so `jpg raw` writes both and `raw jpg` does not.
Words that add nothing are refused: `Missing or unknown recording types, ...`.

**The frame rate is `host_framerate`'s, and 30 when that is 0.** So a recording is always at a fixed step: a second of video is a
second of the demo, however long it took to draw.

## The files

- Pictures: `<name>%04d.tga` (`FUN_180212010`), the back buffer read at its own size, three bytes a pixel. A number past 9999 grows
  a digit. The TGA is 18 bytes of header, type 2, 24 bits, 0x20 (the top row first), then blue, green, red (`FUN_180248640`).
  **A file of that name already there is written over**: the engine warns `file already exists`, queues `endmovie` and writes it
  all the same (`FUN_180211db0`). This viewer refuses at the start instead (`docs/ABOVE-VALVE.md`).
- The name: refused when it is empty or holds `\\`, `:`, `..` or a line end (`FUN_180176d10`, `COM_IsValidPath`).
- Sound: `<name>.WAV` (`FUN_18008f400`), 44,100 a second, 16 bits (`FUN_1800432a0`). `StartMovie: File <x> already exists`
  refuses the start.
- `endmovie` with nothing recording says `No movie started.`

## The frame (`FUN_18008f9a0`, whose telemetry names it `CL_TakeSnapshotAndSwap`)

The picture is taken after the whole frame is drawn, HUD included, just before the buffers swap. **The first is number 0**: the
start zeroes the count and it rises after each picture. A frame drawn while the console is open is not taken, which is what the start
message means by *after console is cleared*, and it does not raise the count.

## What recording changes while it runs

- The start keeps the old `host_framerate` and sets it to the recording's rate; `endmovie` puts it back (`FUN_18008d000`).
- The console's notify lines are not drawn (`FUN_1800b4a20`).
- The mixer's extra updates between frames stop (`FUN_18002b350`), so sound is mixed by the frame's time alone.
- The WAV's header is written at the start with its sizes 0 (`FUN_180055e20`) and filled in at the end, so a crash leaves a file
  `movie_fixwave` exists to repair.
- **`volume` scales what is written** (`FUN_18001f1a0`): the paint buffer times the master volume (`FUN_18002bf20`), cut to a whole
  number and held at 16 bits' limits. The published engine family's master volume is 0 while the game has no focus and
  `snd_mute_losefocus` is 1 (*interpolated*: not read in this function), so a TF2 movie recorded behind another window would be
  silent. This viewer's is not (`docs/ABOVE-VALVE.md`).
- `host_framerate` is declared "0" with no flags (`FUN_18000d820`); how it sets a frame's length is finding 118's.

## Here

`ViewerSession.Movie.cs` runs both commands and `--movie`. Every clock a frame moves by reads one `FrameTime`, and what is playing
moves with its place, volume and channel to an OpenAL device that renders into memory, since the engine's one mixer goes on.
**`avi` is written here and refused by TF2** ("AVI is no longer supported!", still so in the engine.dll of 2026-12-23). What it wrote is left in
the SDK's `public/avi/iavi.h`: a rate over a scale, 24-bit pictures blue first, PCM. Ours is that with OpenDML's index, so it passes 4 GB and is
readable to its last second if the recording is cut off (`AviWriter`). The menu and `--movie` write it unless told `raw`; `startmovie` alone does not.
*Measured* (2026-12-25, `Demo1_117000_HeavyKritz` from tick 1500, 1920 by 1080 at 60 a second): `--movie clip 1500 1834 avi raw` writes both from the same
frames, and `ffmpeg` reads the AVI's 300 pictures and 5 seconds of sound the same to the bit as the TGAs and the WAV. A second recording's viewer was killed
at 4.7 GB: `ffmpeg` and Windows' Media Foundation both open what was left as 748 pictures, 12.47 seconds, of the 759 that had been written. `avifil32` reads a
short one in a test. **No video editor has been tried.**
Past 1,024 parts (978 seconds of 1080p at 60 a second, *by arithmetic*) a part of the file is indexed again each second until it ends, so the last second is still all a cut-off costs: `ffmpeg` read 1,700 pictures
of 1,700 from a file with an index small enough to have such parts, and 1,681 of 1,681 from a copy taken in the middle of one (*measured*, 64 by 48, a scratch run).
**A device's name is no refusal in TF2**: `COM_IsValidPath` (`FUN_180176d10`) looks for five strings, none of them `CON` or `NUL`. Windows 11 build 26300 writes
`CON.avi`, `AUX.avi`, `PRN.avi`, `COM1.avi` and `LPT9.avi` as files, and turns `nul` into the device, which is outside the folder and refused as such.
Not written: JPEG, and `h264`, which needs QuickTime. `host_framerate` itself is left as it was while a movie runs, where the
engine sets it and puts it back: the step is the same, and only asking for its value would tell.

**The picture was first read after the swap and is now read before it, as the engine reads it.** On a flip chain of two, buffer 0
is the other buffer once presented, so a playing demo's pictures would have been late by a frame or more, and its first picture
older than the movie. A review found it (*reasoned from the swap chain's rules, not measured*). Every `--shot` had been taken the
same way and none showed it, since a shot is of a paused frame.

## Not read

`FUN_180047fa0`'s caller, which treats a recording like a paused tool.
