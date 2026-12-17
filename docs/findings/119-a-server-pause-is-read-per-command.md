# 119. A recorded server pause is read per command, and a server info clears it (2026-12-16)

**Why this was read.** While reading for D283's group G, the lead found that `DemoHost` read a recorded `svc_SetPause` and
dropped it (B949). The timeline's clock already honoured the pause (B880 review 13), so the gap existed only on the path
that replaces it. This entry records what the engine does with the flag, and two conclusions that were wrong first.
**Evidence class:** read from published source where an SDK line is cited, *decompiled* where an engine.dll address is.
The addresses belong to the build Ghidra holds (`docs/memory/a-static-address-is-the-imported-builds.md`).

## One flag, many readers

`ProcessSetPause` writes `cl.m_bPaused` (`+0x1bc`), and `cl.IsPaused()` (`0x1800a47c0`) answers it. Nothing on the client
keeps a second copy, so every effect of a pause is one of the readers of that query. B949 in `docs/RISKS.md` lists them
with their lines. The ones that decide what is drawn: the client tick stops advancing (`CL_ReadPackets`), curtime drops
the tick remainder and the frame time is 0 (`_Host_RunFrame`, `GetTime`, `GetFrameTime`), interpolation and
extrapolation turn off (`c_baseentity.cpp:3226-3229`), the viewmodel adds no partial frame
(`c_baseviewmodel.cpp:184-187`), and the crosshair is hidden (`hud_crosshair.cpp:125`), which the first round missed.

## A second server info unpauses (decompiled)

The SDK has no line that unpauses on a new server. The clear `svc_ServerInfo` runs (`0x1800a1be0`) calls `0x180067060`
first, and that function writes 0 to `+0x1bc`. So a demo that pauses and then changes level plays the new level
unpaused, though no `svc_SetPause` says so. A port that keys only on `svc_SetPause` would hold the pause across the
change.

## Prediction reads the pause per command, not per frame

`CPrediction::Update` copies `IsPaused()` into `m_bEnginePaused` (`prediction.cpp:1714`). A command run then has a frame
time of 0 (`:895`) and leaves the tick base where it was (`:975-978`). **The first reading applied the frame's pause to
every command the frame ran.** This is wrong, because `ComputeFirstCommandToExecute` (`:1434`) restores the first
`skipahead` commands from their slots, which hold what each command left when it ran, at the pause of *that* frame.
Only the commands after them run at this frame's pause. A port that re-runs every command from the packet must
therefore remember the pause each command last ran at. This one keeps it in the input ring.

The tick base follows from this. `m_nTickBase` is a `DEFINE_PRED_FIELD` sent in the table (`c_baseplayer.cpp:403`), so
the acknowledgement check compares it exactly. If the server ran a command paused and the client did not, the networked
tick base is one short of the predicted one. That is a prediction error, even when the origin and velocity agree.

**The second wrong turn was recovering the tick base from a time.** The first draft kept each predicted command's
curtime as a float and rounded it back to ticks for the comparison. That is arithmetic, and it fails on any long-running
server: at a tick base of 2,208,000 (about nine hours at 66 ticks a second) curtime is 33,120 seconds, where one unit in
the last place of a float is about a quarter of a tick, so a few dozen accumulated commands land a tick off and the
exact comparison reports an error the engine never sees. Every review seat and the lead found it independently in
round 3, and round 4 found the same accumulation still feeding the stun fade's last command time. The engine never
makes that trip: `m_nTickBase` is an integer, and curtime is computed from it before each command
(`prediction.cpp:894`, `:1635`). The port now carries the integer the same way.

## The wrong turn: "the teleport list covers `EF_NOINTERP`"

`C_BasePlayer::PostDataUpdate` ends `if ( engine->IsPaused() || bForceEFNoInterp ) ResetLatched();`
(`c_baseplayer.cpp:957-961`). The first draft ported only the pause half. Its reasoning was that `ProcessTeleportList`
resets every no-interpolation entity at render start anyway. Review round 1 killed this. `ProcessTeleportList`
(`c_baseentity.cpp:3056-3082`) tests `Teleported() || IsNoInterpolationFrame()` *at render start*. When a
no-interpolation update is followed in the same frame by a plain one, the flag is gone by then. The entity leaves the
list with no reset, and only `PostDataUpdate`'s own reset clears the first update's history. Both halves are now ported.

## What was measured about our own suite

Before B949, forcing the frame time to 0 on every frame left 5,094 scene tests green. No test read the paused frame
time. Each site now has a conformance test with a control, and each reddened when its line was sabotaged.
