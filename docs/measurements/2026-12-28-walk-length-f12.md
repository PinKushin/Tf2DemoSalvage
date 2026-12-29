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

## Verdict
