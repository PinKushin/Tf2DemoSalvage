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

Commit `7bd61233d` (code of `21bfe4176`). Other agents' builds waited while each run had the lock; the load was not recorded. Mean frame, in the order run after the cold ones (Debug 5.65 ms, Release 5.83 ms, both *pov*):

| | Debug | Release |
|---|---|---|
| pov, first round | 5.30 ms | 5.73 ms |
| stv, first round | 15.45 ms | 11.86 ms |
| stv, second round | 12.20 ms | 12.12 ms |
| pov, second round | 5.87 ms | 5.55 ms |

**The Method's sampler was wrong for this question.** `dotnet-trace` stops a thread where it polls for a collection, and gave 30 percent of the game thread to `Buffer.BulkMoveWithWriteBarrier`, which holds such a poll. The kernel's own samples (WPR, the scheduled tasks of finding 101, a 40-second run of the Debug build on each demo,
seconds 5 to 14 of the capture, all with stacks) give it 1.5 percent. The shares below are theirs, of `ViewerSession.RenderFrame`; the times are the share of a mean frame, 10.8 ms for *stv* (that run's own) and 5.4 ms for *pov* (the Debug runs', since the capture's own mean, 10.36 ms, is of another stretch of the match).

| what | stv | pov |
|---|---|---|
| `EntityModelSet.Instances` (pose) | 29.2 %, 3.15 ms | 21.6 %, 1.17 ms |
| `DemoHost.RunFrame` | 13.6 %, 1.47 ms | 22.8 %, 1.23 ms |
| `BurstEffects.StepOver` | 9.5 %, 1.03 ms | 12.2 %, 0.66 ms |
| `FrameParticles.BuildOver` | 10.5 %, 1.13 ms | 8.0 %, 0.43 ms |
| `Device3D.SetCamera` | 10.1 %, 1.10 ms | 4.3 %, 0.23 ms |
| `EntityBeams.Build` | 5.9 %, 0.64 ms | under 2 % |
| of it, the leaves of each beam's box | 4.2 %, 0.46 ms | not read |
| `DemoMoments.PropsInto` | 5.0 %, 0.54 ms | 4.7 %, 0.26 ms |
| `MomentScene.Build` | 4.0 %, 0.43 ms | 4.2 %, 0.23 ms |
| `EntityModelSet.SimulatePass` | 3.4 %, 0.37 ms | 3.3 %, 0.18 ms |
| `OverlayRenderLists.Order` | 2.4 %, 0.25 ms | 1.2 %, 0.06 ms |

About 3 percent is the allocator, most of that its own tracing under WPR.

**`DemoMoments.PropsInto`, taken apart** from the same captures (2026-12-29; 429 samples of *stv*, 361 of *pov*, so a part of a tenth is some 40 samples). Shares of it, and the time that is of the frames above; what is inside another is indented:

| part | stv | pov |
|---|---|---|
| `DemoHost.PropsInto`, the entities | 85 %, 0.46 ms | 56 %, 0.15 ms |
| - `Prop`: is it as it stood, else made anew | 49 %, 0.27 ms | 32 %, 0.08 ms |
| - - `ReceivedProp.Of`, the wire's part | 20 %, 0.11 ms | 9 %, 0.02 ms |
| - the rest: every entity asked whether a view has it, the sort | 36 %, 0.19 ms | 24 %, 0.06 ms |
| `RagdollProps.Fill`, the corpses' models, gear, body groups, gibs | 12 %, 0.07 ms | 39 %, 0.10 ms |

## Verdict

No method dominates: the frame is many small costs, and the largest that are the viewer's own and not the engine's are half a millisecond each in a busy SourceTV match, less in a player's demo. No difference between Debug and Release is shown, as both are optimized (D176): in the first round of *stv* Debug took 3.59 ms longer, but its own two runs differ by 3.25, in the
second round 0.08, and in *pov* each was the faster once.
