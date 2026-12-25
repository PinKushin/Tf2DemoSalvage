# What a full match holds once the read-ahead has finished

## Observation

`2026-12-24-collector-budget.md` names a peak working set for two full matches, taken over about two minutes. A review asked
whether the read-ahead (`DemoPlayback.Walk`), whose snapshots a seek resumes from, had finished by then. An exploratory run
that played longer kept growing past those peaks, then went flat as the processor time in use fell by about a core.

## Question

How much memory does the viewer hold on a full SourceTV match after the read-ahead has finished?

## Prediction

Flat from about 150 seconds after the start, at about 4.4 GB of working set and 6.8 GB of private bytes.

## Method

Release build, 1280x720, no user config, `demostf-cp_process_f12-2026-08-08-2207.dem --tick 20000 --spectate flick --first-person
--measure 150 +fps_max 60 +volume 0`, playing from the start. Working set, private bytes and processor cores in use sampled every
five seconds from outside, for the whole run. The cap at 60 frames a second leaves the processor time readable.

## Control

The cores in use must fall by about one and stay down, or the read-ahead was still running and the plateau is not the end.

## Environment

The owner's machine, Windows 11, .NET 10.0.16, 32 GB.

## Result

