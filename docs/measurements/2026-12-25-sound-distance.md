# How loud a sound is from across a room, beside TF2

B1038, 2026-12-25. `b1023pyrostv.dem`, a SourceTV demo recorded on itemtest for this: one pyro who fires a flare gun every two seconds, seen from the
map's origin, some 570 units away. TF2's film is `startmovie` at `host_framerate 30`; its camera had turned a little by then, so the two ears are taken
together. Ours is `--movie` over ticks 3400 to 4000 with `TF2VIEW_CAMERA="0 0 0 0 0" +host_framerate 30 +cl_interp 0 +cl_interp_ratio 1 +cl_updaterate 66`.
The build with the fix is `e40cf0e97`; the one before is `47d61459b`, which has the old curve and is otherwise the same for a flare gun.
To repeat it, add `raw` after the last tick: since 2026-12-25 `--movie` writes one AVI without it.

RMS of both ears together, a quarter of a second at a time, from 0.75 s before the first shot heard, 16-bit samples:

| | hum | | | shot 1 | | | | | | | | shot 2 | |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| TF2 | 2590 | 2626 | 2724 | 6417 | 5516 | 5023 | 3391 | 3416 | 3043 | 2840 | 2738 | 5692 | 6035 |
| fixed | 2591 | 2476 | 2553 | 6389 | 5181 | 4976 | 3486 | 3251 | 3013 | 2814 | 2631 | 5678 | 5760 |
| before | 1828 | 1731 | 1818 | 1910 | 1813 | 2042 | 1991 | 1850 | 1890 | 1843 | 1751 | 1825 | 1976 |

**Verdict.** With the engine's curve the hum and the shots are within 7 percent of TF2's; before, a shot could not be told from the hum. The rest of the
difference is not looked into. TF2's film goes through the room's reverb (B1020) and ours does not. One place, one distance, and nothing in the way:
a wall is B1039.
