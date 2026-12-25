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

`5649b81c6` against beta.71, in the order run. Mean frame, collector pause a frame, young and next generation collections
over the whole run's play, peak working set, whole run. The machine: Core i5-10600K (12 logical processors), 32 GB, GeForce
RTX 3060.

**Four runs were added after the twelve:** the first three f12 runs shared the machine with three code reviews, so f12's server
and workstation runs were taken once more with nothing beside them; and koth_product once each with the viewer held to two logical
processors (processor affinity 3, inherited at its start), since the reviews asked what two collector threads do there.

| demo | build | frame ms | pause ms | gen0 / gen1 | peak GB | run s |
|---|---|---|---|---|---|---|
| f12, three reviews running beside | server | 10.57 | 0.05 | 4 / 2 | 3.99 | 138 |
| f12, reviews running beside | workstation | 10.22 | 0.77 | 387 / 66 | 3.87 | 126 |
| f12, reviews ending | beta.71 | 8.33 | 0.19 | 266 / 15 | 6.02 | 204 |
| f12 | server | 8.85 | 0.08 | 5 / 3 | 4.23 | 125 |
| f12 | workstation | 9.47 | 0.78 | 436 / 76 | 4.05 | 119 |
| f12 | beta.71 | 8.45 | 0.19 | 265 / 15 | 6.07 | 207 |
| koth_product | server | 5.63 | 0.06 | 7 / 2 | 3.99 | 111 |
| koth_product | workstation | 5.99 | 0.46 | 494 / 90 | 3.76 | 104 |
| koth_product | beta.71 | 4.51 | 0.32 | 533 / 219 | 6.67 | 202 |
| koth_product | server | 5.68 | 0.06 | 7 / 2 | 3.96 | 103 |
| koth_product | workstation | 5.86 | 0.48 | 493 / 94 | 3.76 | 106 |
| koth_product | beta.71 | 4.44 | 0.31 | 528 / 234 | 7.12 | 214 |
| f12, added | server | 8.73 | 0.08 | 4 / 4 | 4.22 | 120 |
| f12, added | workstation | 10.03 | 0.80 | 397 / 71 | 4.02 | 121 |
| koth_product, two processors | server | 10.69 | 0.09 | 4 / 1 | 3.83 | 132 |
| koth_product, two processors | workstation | 11.80 | 0.63 | 260 / 55 | 3.63 | 141 |

## Verdict

**The control held:** collections fall 65 to 100 times and the pause a frame to under 0.1 ms.

**The server collector is faster where the machine was quiet:** on koth_product by 0.27 ms of 5.93, where one build's two runs
differ by at most 0.13; on f12's two quiet pairs by 0.62 and 1.30 ms, where the workstation's two runs differ by 0.56 and the
server's by 0.12. The disturbed f12 pair went the other way by 0.35 and is no evidence for either. With two processors it was
faster too, by 1.11 ms, one run of each.

**It costs about 0.2 GB of peak working set.** Whole runs differ by about what one build's own two
runs do.

**Against beta.71** a frame is still longer: about 0.4 ms on quiet f12, 1.2 ms on koth_product. A whole run takes a little
over half the time, and peaks at 4.0 to 4.2 GB where beta.71 peaked at 6.0 to 7.1.

Not measured: a machine with 8 GB, and playback after the read-ahead has finished, when there is less garbage to collect.

