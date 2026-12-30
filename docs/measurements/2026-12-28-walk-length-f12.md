# How long the walk ahead runs on f12 (B1218)

## Observation

2026-12-28-walk-ahead-pairs-f12.md: the walk ahead may cost the frame while it runs, and lengthens the collector's pauses. How long that lasts in a real match is not known.

## Question

How many seconds after it begins does the walk reach the end of `demostf-cp_process_f12-2026-08-08-2207.dem`, with the demo playing beside it?

## Method

That file's command with `--measure 230`, in a build with a print that is never committed: the walk says its tick and the seconds since it began at every 10,000th frame, and once more when it ends. One run.

## Control

The line at the end says whether it ended at `dem_stop`, and at which tick; the ticks between must rise.

## Environment

The owner's machine, a Debug build of `5b79ba800` with the print.

## Result

| tick | 9999 | 19999 | 29999 | 39999 | 49999 | 59999 | 69999 | 79999 | 89999 | 96628, the end |
|---|---|---|---|---|---|---|---|---|---|---|
| seconds since it began | 17.0 | 28.2 | 41.5 | 57.7 | 79.0 | 99.7 | 121.6 | 141.5 | 161.2 | 175.4 |

It ended at `dem_stop`. The load beside the run was not recorded.

## Verdict

175 seconds, for a match of 24 minutes. A viewer who starts at the beginning has the walk beside him for about the first three minutes, once; one who jumps to tick 30000 for about two and a quarter minutes after he lands.
