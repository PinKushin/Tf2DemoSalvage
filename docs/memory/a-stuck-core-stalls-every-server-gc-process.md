---
name: a-stuck-core-stalls-every-server-gc-process
description: Tests and csc crawl at near-zero CPU on an idle machine when one process pins a core; set DOTNET_GCNoAffinitize=1.
metadata:
  type: project
---

2026-12-23: test runs of 8 s took minutes, `csc` "hung", machine 14 % busy, testhost near 0 % CPU. `dwm` was holding 1.1 cores.

**Why:** *interpolated*: server GC (testhost's `System.GC.Server`, the compiler) ties one GC thread to each core; the one on the held core waits, and
every collection waits for it. *Measured*: same test, same minute: over 28 s as set up, 4 s with `DOTNET_GCNoAffinitize=1`, 4 s with `DOTNET_gcServer=0`.
A workstation-GC process (`pwsh`) was never slow, so a speed check in one says nothing.

**How to apply:** a build or run slow after no change: look for a process at one full core (`Get-Counter '\Process(*)\% Processor Time'`),
then `export DOTNET_GCNoAffinitize=1`. Before blaming the edit: run the same filter on main. See [[a-with-switch-expression-can-hang-the-compiler]].
