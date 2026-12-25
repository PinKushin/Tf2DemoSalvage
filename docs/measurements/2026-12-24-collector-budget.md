# What the garbage collector's small budget costs a played frame

## Observation

Playing beside the read-ahead (`DemoPlayback.Walk`), the rebuilt viewer's `gc:` line read four to five times the pause a frame of
beta.71, and its young generation was collected about 20 times a second. An exploratory run with `DOTNET_GCgen0size`
raised was faster on both demos below. That variable has no runtimeconfig name, and users set no environment variables
(D210). The workstation collector caps the young generation while collection is concurrent; the server collector does not, and
every setting it needs can be carried by the app.

## Question

Does the server collector with two heaps, a fixed budget and no heap tied to a core make a played frame shorter than the
workstation collector does, in the same build? What does it cost in memory and loading? How far is each from beta.71?

## Method

Release builds, 1280x720, `--autoplay` from the tick, `--measure 25 +fps_max 0 +volume 0`, no user config, one viewer at a
time and nothing else built or tested beside it. Mean frame time over seconds 5 to 25 of play, weighted by frames. Peak
working set and whole run time (load, seek and play) sampled once a second from outside.

- f12: `demostf-cp_process_f12-2026-08-08-2207.dem`, tick 61000, first person on `flick`.
- koth_product: `demostf-koth_product_final-2026-08-07.dem`, tick 30000, free camera.

Order, for each demo: server, workstation (`DOTNET_gcServer=0`), beta.71, server, workstation, beta.71.

## Control

The `gc:` line must name fewer collections with the server collector, or the setting did not arrive. The two runs of one build
bound the noise: a difference no larger than theirs says nothing.

## Environment

The owner's machine, Windows 11, .NET 10.0.16.

## Result

