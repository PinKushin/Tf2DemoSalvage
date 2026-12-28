# Where the processor's time in a frame goes (B1217)

## Observation

A mean frame of a match takes about five milliseconds, nearly all of it the processor's, where TF2 on the same machine was read at about one (`cp_badlands`, another view). B1214's runs put more than half of ours in the phase named `camera`, which holds
the pose and the particles.

## Question

Which methods of the game thread cost most of a frame, in a player's match demo and in a busy SourceTV match, in a Debug build (what the owner runs) and in a Release build (what users get)?

## Method

`tf2demoview <demo> --tick <n> --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1` and the window off the screen, one run at a time under the machine's exclusive lock, the whole output kept. The demos: `20171113_2240_cp_badlands_red_blu.dem` from
tick 20000 (*pov*) and `demostf-cp_process_f12-2026-08-08-2207.dem` from tick 30000 (*stv*). One cold run of each build thrown away, then two rounds of Debug and Release on both.

Then `dotnet-trace collect` round the same command, once for each demo and build, read by the `cpu-trace` probe: the last 13 seconds, the thread with samples under `ViewerSession.RenderFrame`, inclusive times.

## Control

The parts of the frame line must add up to the frame (`unaccounted` near 0), and the ticks advanced must be about 66.7 for each second. In a trace, `RenderFrame`'s share must agree with the phases' sum, and a method the counters also time must stand near its counter.

## Environment

The owner's machine, `release/beta.76` at `21bfe4176`, the viewer's own size for this command.

## Result

## Verdict
