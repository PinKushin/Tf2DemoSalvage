# A recorder's taunt, beside TF2's film of it (2026-12-26)

## Observation

The viewer stayed inside a recorder's head while he taunted (B1042). TF2's film of the same demo slides the view out behind him and back.

## Question

With TF2's camera ported from the source, does the same demo give the same pictures?

## Method

`b1042_soldier_taunt_2fort_pov.dem`, a soldier's taunt on `ctf_2fort` from tick 320 to 530. TF2's film is its own `startmovie` at 1280x720 and 30 pictures a second, from the demo's beginning. Ours: `--movie ... 1 620 raw -w 1280 -h 720 --first-person
+host_framerate 30`, Release, at `fix/b1042-taunt-camera`.

The distance is read off the picture: two corners of the far wall stand on one plane, so their spacing goes as `Z / (Z + distance)`; the settled picture is taken for 150, so the numbers are shares of the settled distance times 150 and not units. The
corners are found by matching a patch of a first-person picture, to a fraction of a pixel.

## Control

Two first-person pictures of each film give 0.0. The wall comes out 434 away in TF2's film and 433 in ours.

## Environment

The owner's machine; TF2 of 2026-12-23. The two films' numbers are two apart, since each begins at its own moment.

## Result

| TF2's picture | distance | viewer's picture | distance |
|---|---|---|---|
| 143 | 0.0, in his head | 141 | 0.0, in his head |
| 144 | 0.0, his body drawn | 142 | 0.0, his body drawn |
| 145 | 73.1 | 143 | 72.9 |
| 146 | 127.7 | 144 | 127.5 |
| 147 and 148 | 149.8 | 145 and 146 | 150.0 |
| 149 to 237 | 150.0 | 147 to 236 | 150.0 |
| 238 | 0.0, in his head | 237 | 0.0, in his head |

He is out for 94 pictures in TF2 and 95 here, one more: where the pictures fall between the ticks differs. Side by side at TF2's 144, 145 and 200, his pose, his hats, his weapon and the picture it is hidden in are the same.

**Two faults the pictures showed.** His launcher stayed one picture longer in the first film of ours: the event that hides it is one frame into the taunt, and a movie's frame was the way between two ticks, a hair under 1/30 of a second. It is the step itself
now (`PlaybackPresenter.FixedStep`), as TF2's is, for every frame of a film however long (`FixedStepPlaybackTests`). And a ball on the floor behind him shines far more than TF2's, which is not the camera's (B1054).

## Verdict

**They agree**, within 0.2 of 150, for one soldier who stands still with a level view. **Not measured**: a taunt while he turns, one in the open, a taunt item with its own distance, the stun, the loser's state, the high five and the Halloween conditions, which are the
source's lists held by tests.
