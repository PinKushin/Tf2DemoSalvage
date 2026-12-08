# Lists the places a C# change takes the whole-demo shape D283 removes, for a reviewer to judge. It reports and
# never fails: every hit is a question ("does the engine hold this per frame?"), not a verdict.
#
# WHY (D283, owner 2026-12-08). The playback core was built as a whole-demo function of the tick, where TF2 reads
# the demo from the front and steps small state once a frame. Rule-level parity audits and every review for months
# read rules inside that shape and never asked about the shape itself. Then the structure audit wrote "every consumer
# reads through IMomentSource" from a header. A count showed 13 files using that interface and 83 naming
# DemoTimeline directly. The owner asked that reviews check "this sort of thing" from here on, with a tool.
# The hook .claude/hooks/tf2-review-checks-structure.ps1 refuses a review brief that does not ask for this script's
# output to be judged.
#
# USAGE
#   pwsh build/structure-check.ps1                      # added .cs lines since main, working tree included
#   pwsh build/structure-check.ps1 -Base origin/main
#   pwsh build/structure-check.ps1 -Census IMomentSource,DemoTimeline
#                                                       # how many files under managed/ name each type; the check
#                                                       # for any "every X goes through Y" claim. Text count:
#                                                       # comments count too, so read the listed files.
param(
    [string]$Base = 'main',
    [string[]]$Census = @()
)
$ErrorActionPreference = 'Stop'

if ($Census.Count -gt 0) {
    # `pwsh -File` passes "A,B" as one string; split it.
    foreach ($name in ($Census -split ',' | Where-Object { $_ })) {
        $hits = @(git grep -c -w -- $name -- 'managed/*.cs')
        $total = 0
        foreach ($h in $hits) { $total += [int]($h -split ':')[-1] }
        "$name : $($hits.Count) files, $total lines"
        $hits | Sort-Object { - [int](($_ -split ':')[-1]) } | Select-Object -First 15 | ForEach-Object { "  $_" }
    }
    exit 0
}

# Each pattern marks a shape the engine does not have; the comment says which engine shape to compare with.
$checks = [ordered]@{
    # The band D283 removes. New code must not lean on it (except to delete it).
    'old-band'      = '\b(DemoTimeline|ScenePropTrack|InterpolatedHistory|IMomentSource|TimelineWindows|TrackSlots)\b'
    # "What is true at tick T" queries. The engine reads live state that the packet read mutated.
    'tick-query'    = '\b\w+At\s*\(\s*[^)]*\b[a-z]*[Tt]ick\b'
    # Seek handling inside per-frame code. The engine's frame has no seek; demo_gototick reloads and replays.
    'seek-in-frame' = '\b\w*(Seek|Seeked|Rewind|Jumped)\w*\b'
    # Knowing the future: whole-demo lists, later deletes, an entity's last tick.
    'future'        = '\.All\b|\bDeletedAfter\b|\bLastTick\b|\bFirstTick\b|\bNextTick\b'
    # Windows over whole-demo lists, re-read each frame. The engine fires a temp entity once, from the packet.
    'window'        = '\b\w*Window\w*\b'
    # Scans backwards through history to recover state the engine would simply hold.
    'scan-back'     = '\bfor\s*\([^;]*;[^;]*;\s*\w+\s*--\s*\)|\bScanBack\w*\b'
}

$diff = git diff -U0 --no-color $Base -- '*.cs'
$file = ''
$line = 0
$found = @{}
foreach ($check in $checks.Keys) { $found[$check] = 0 }
foreach ($row in $diff) {
    if ($row -match '^\+\+\+ b/(.+)$') { $file = $Matches[1]; continue }
    if ($row -match '^@@ -\d+(?:,\d+)? \+(\d+)') { $line = [int]$Matches[1]; continue }
    if ($row.StartsWith('+') -and -not $row.StartsWith('+++')) {
        $text = $row.Substring(1)
        if ($text -notmatch '^\s*//') {
            foreach ($check in $checks.Keys) {
                if ($text -match $checks[$check]) {
                    $found[$check]++
                    "${file}:${line}: ${check}: $($text.Trim())"
                }
            }
        }
        $line++
    }
}
''
'summary: ' + (($checks.Keys | ForEach-Object { "$_ $($found[$_])" }) -join ', ')
'For each hit: name the engine function this mirrors (file:line), and say whether the engine holds this state per'
'frame or we derive it from a tick or from the whole demo. A hit in code that deletes the old band is expected.'
exit 0
