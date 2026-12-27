# Why the collector stops the whole viewer for so long (2026-12-26)

## Observation

With the viewer mixing its own sound (B1020, D304), every gap left in it came while .NET's collector had stopped all threads: 115 to 573 ms in play. Such a stop is a hitch in the picture too, whatever plays the sound.

## Question

Which collections are these, and why are they long? Does beta.74 have them as well? What makes them short?

## Method

The runtime's own events (`Microsoft-Windows-DotNETRuntime:0x1:4`), asked for with `DOTNET_EnableEventPipe` and its fellows, so beta.74's released program writes them as well as a build of ours. Read with the TraceEvent library by a small program, not kept in the
repository: for each collection its generation, reason, stop and the part of it spent waiting for threads, the MB kept, and the memory in use.

Two demos: `hudref-cp_process_f12-2026-10-17-pov.dem` from tick 2500 through its recorder's eyes, and the SourceTV recording `demostf-cp_process_f12-2026-08-08-2207.dem` from tick 1500 through one player's. Release builds, the owner's configs, the window off the screen.

1. **As it is**: beta.74 and `7ed5b6181`, a minute of play each (`--measure 60`), with other agents' work beside it.
2. **On processors held busy**: from 25 s after play begins, for 60 s, the viewer is held to four of the twelve and four endless loops to the same four. So the load is the same for each build, and the rest of the machine does not matter. SourceTV only.
3. **What it costs**: `--measure 20 +fps_max 0`, each build twice in turn, nothing held.

Three builds in 2 and 3: `7ed5b6181`; the same with the walk ahead and the recorder at normal priority; and that with `System.GC.Gen0MaxBudget` 32 MB. A fourth, 16 MB, in 2 alone. One run each in 1 and 2.

## Control

Two of the stops in each run have the reason 17, a collection asked for: the two the viewer asks for as a demo loads (D199), at the times its log gives. The setting's arrival was read back in a small program with `GC.GetConfigurationVariables`: `GCGen0MaxBudget=33554432`
with `System.GC.Gen0MaxBudget` in its runtimeconfig, 209715200 without; `System.GC.Gen0Size` and `System.GC.Gen1MaxBudget` changed nothing. It shows in the number of collections too.

## Environment

Core i5-10600K (12 logical processors), 32 GB, Windows 11, .NET 10.0.16.

## Result

### As it is

| | collections of 20 ms or more | longest in play | memory in use |
|---|---|---|---|
| beta.74, the recorder's eyes | 16 | 202 ms | 71 to 83 % |
| `7ed5b6181`, the recorder's eyes | 13 | 243 ms | 73 to 81 % |
| beta.74, SourceTV | 20 | 252 ms | 68 to 81 % |
| `7ed5b6181`, SourceTV | 15 | 135 ms | 69 to 79 % |

These count from the program's start. None in play is of the oldest generation: they are of the first and second, of small objects, and take 0.4 to 1.1 ms for each MB kept: 131 ms for 293 MB, 252 for 277, 140 for 126. Play is taken to begin at the second of the two asked for. The two asked for take 316 to 499 ms, before anything sounds.

### On processors held busy

| SourceTV, 60 s | gaps in the sound | stopped, all told | longest | of which waiting for threads |
|---|---|---|---|---|
| `7ed5b6181` | 4 | 6,140 ms | 2,463 ms | 2,449 ms |
| at normal priority | 0 | 236 ms | 81 ms | 0.2 ms |
| and 32 MB | 0 | 626 ms | 59 ms | not taken out |
| and 16 MB | 0 | 773 ms | 46 ms | not taken out |

Five stops did it in the first: 447, 2,463, 1,798, 1,344 and 86 ms. The collections themselves took 8 to 38 ms of each. The viewer used 1.1 of the four processors there, and 1.4 to 1.8 with the walk at normal priority, and its frame rate, the mean of the log's lines, went from 46 to 33 a second
(39 with 32 MB, 20 with 16): the walk was under way in all four.

**Again, with beta.74 and a control** (review 5, one run each, in the order shown): from here on a gap is counted at whatever volume is set, since the window behind another is muted (`snd_mute_losefocus`), and a build of the shipped code with nothing but the two priorities put back has to show gaps,
or the count is worth nothing.

| SourceTV, 60 s, four held processors | gaps in the sound | stopped, all told | longest |
|---|---|---|---|
| the control, both threads below normal | 21 | 11,905 ms | 2,129 ms |
| as shipped | 0 | 572 ms | 56 ms |
| beta.74's released program | does not count them | 5,465 ms | 2,117 ms |

The log's frame rate was 49 a second in the first, 56 in the second and 57 in beta.74, so what the walk took from the frame above does not show here.

### What it costs

| mean ms a frame | the recorder's eyes | SourceTV |
|---|---|---|
| `7ed5b6181` | 6.20, 6.23 | 21.87, 15.10 |
| at normal priority | 5.06, 3.77 | 15.33, 12.57 |
| and 32 MB | 3.78, 5.42 | 14.45, 12.65 |

The collector's share is 0.11 to 0.17 ms a frame in the first, 0.04 to 0.17 in the second and 0.02 to 0.20 in the third.

**Opening, reading ahead and a film**, 200 MB against 32, the code of `a8939640b`, the SourceTV demo, twice each in turn. Seconds to the log's "memory after load", seconds the walk ahead took to the demo's end, and a film of ticks 1500 to 3500 at 60 a second:

| | opened in | the walk | peak memory | collections, first / second generation | the film's 1,800 pictures | peak memory | collections |
|---|---|---|---|---|---|---|---|
| 200 MB | 39.9, 56.1 s | 233, 241 s | 4.34, 4.25 GB | 55 / 13, 46 / 13 | 52.4, 40.6 s | 1.77, 2.00 GB | 31 / 6, 31 / 4 |
| 32 MB | 62.9, 41.3 s | 238, 199 s | 4.06, 4.07 GB | 289 / 52, 289 / 63 | 60.3, 46.9 s | 1.70, 1.79 GB | 179 / 24, 165 / 28 |

The processor was 21, 40, 59 and 17 percent busy before them, in the order 200, 200, 32, 32, which the times to open follow. The collector stopped everything for 0.3 and 0.8 s longer in the films with 32 MB, so for a small part of the difference between them; so the film was made
again, six times, with the processor time the program used:

| in this order | 200 MB | 32 | 32 | 200 | 200 | 32 |
|---|---|---|---|---|---|---|
| the pictures, s | 42.3 | 33.5 | 34.1 | 36.0 | 54.8 | 53.6 |
| processor time, s | 207 | 177 | 178 | 184 | 209 | 222 |

200 s of processor time in the mean with 200 MB and 192 with 32: no difference these runs can show, nor in opening or the walk.

## Verdict

**The stops are the same in beta.74.** What is new is that the sound now stops with them.

**With no processor free, the wait is for our own two background threads**, which ran below normal priority: a thread that gets no processor cannot come to where it can be stopped, and everything waits. At normal priority the wait is gone, and with it stops of up to 2.5 s. It costs frames while the
walk is under way on such a machine, 28 percent there with the priority alone and 15 percent as shipped, with 32 MB (one run each), and none that these runs show where a processor is free.

**With a processor free, a stop is as long as what it keeps**, and 32 MB a heap bounds that: no stop of 60 ms or more in that minute. 16 MB does no better for a sound painted 100 ms ahead.

**The memory in use is not the cause**: 68 to 87 percent throughout, below the 90 at which the runtime turns to full collections.

**Not measured**: a machine with two processors or 8 GB; and what allocates. B1037's smaller snapshots keep less, so they should make each stop shorter: not tried.
