---
name: pmux-dies-with-t3
description: "pmux started from an agent shell died when T3 Code restarted; start a run that must survive through WMI, not pmux alone."
metadata:
  type: project
---

2026-12-25: T3 Code was restarted mid-gate and both pmux sessions (the gate and Ghidra) were gone, "no server running".
The owner expected pmux to protect them. Measured after: a pmux server started from an agent's shell is inside a Windows
job (`IsProcessInJob` true). That the job closing killed it is inferred, not observed.

**Why:** a gate plus the UI suite is about an hour, and a restart throws it away.

**How to apply:** start the script itself with `Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments
@{CommandLine='"C:\Program Files\Git\bin\bash.exe" <script> <args>'}`. Measured: such a process is in no job and in the
owner's desktop session, so UI tests can run from it. It has no console to capture, so the script must write its own log
and a done file. Do not start pmux that way: `new-session` hands over a warm spare server which is still in the job.
**Hide its window**: started so, it opens a console on the desktop, and closing that ends the run without a word (2026-12-26, a gate
gone at its 69th UI test, the viewer left behind; that somebody closed the window is inferred). Pass `ProcessStartupInformation` =
`New-CimInstance -ClassName Win32_ProcessStartup -ClientOnly -Property @{ShowWindow=[uint16]0}`. Not yet tried across a real T3 restart. See [[a-lock-holder-must-time-itself-out]].
