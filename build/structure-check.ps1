# Lists the places a C# change takes the whole-demo shape D283 removes, for a reviewer to judge. It reports, and
# fails only when git does: every hit is a question ("does the engine hold this per frame?"), not a verdict.
# Why it exists, and the hook that asks reviews for its output: D283 in docs/DECISIONS.md.
#
# USAGE (from any folder; paths are the repo's)
#   pwsh build/structure-check.ps1                  # .cs lines added since the merge base with main: commits,
#                                                   # working tree, and untracked .cs files whole
#   pwsh build/structure-check.ps1 -Base origin/main
#   pwsh build/structure-check.ps1 -Census IMomentSource,DemoTimeline
#                                                   # files under managed/ naming each type, in the working tree;
#                                                   # the check for any "every X goes through Y" claim. A text
#                                                   # count: comments count too, so read the listed files.
param(
    [string]$Base = 'main',
    [string[]]$Census = @()
)
$ErrorActionPreference = 'Stop'
# The checkout you are in, from any folder of it (not the script's own: a review runs another worktree's copy).
$top = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { throw 'not inside a git checkout' }
Set-Location $top

if ($Census.Count -gt 0) {
    # `pwsh -File` passes "A,B" as one string; split it.
    foreach ($name in ($Census -split ',' | Where-Object { $_ })) {
        $hits = @(git grep -c -w -F -- $name -- 'managed/*.cs')
        if ($LASTEXITCODE -gt 1) { throw "git grep failed for $name" }
        $total = 0
        foreach ($h in $hits) { $total += [int]($h -split ':')[-1] }
        "$name : $($hits.Count) files, $total lines"
        $hits | Sort-Object { - [int](($_ -split ':')[-1]) } | Select-Object -First 15 | ForEach-Object { "  $_" }
    }
    exit 0
}

# Each pattern marks a shape the engine does not have; the comment names the engine shape to compare with.
# Case-sensitive (-cmatch), so `tick` in a format string or `.All(` in LINQ does not hit.
$checks = [ordered]@{
    # The band D283 removes. New code must not lean on it (except to delete it).
    'old-band'      = '\b(DemoTimeline|ScenePropTrack|InterpolatedHistory|IMomentSource|TimelineWindows|TrackSlots)\b'
    # "What is true at tick T" queries. The engine reads live state that the packet read mutated.
    'tick-query'    = '\b\w+At\s*\([^;{]*\b_?[a-z]*[Tt]ick\b'
    # Seek handling inside per-frame code. The engine's frame has no seek; demo_gototick reloads and replays.
    'seek-in-frame' = '\b\w*(Seek|Seeked|Rewind|Jumped)\w*\b'
    # Knowing the future: whole-demo lists, later deletes, an entity's last tick.
    'future'        = '\.All\b(?!\s*[.(])|\bDeletedAfter\b|\bLastTick\b|\bFirstTick\b'
    # Windows over whole-demo lists, re-read each frame. The engine fires a temp entity once, from the packet.
    'window'        = '\b\w*Window\w*\b'
    # Scans backwards through history to recover state the engine would simply hold.
    'scan-back'     = '\bfor\s*\([^;]*;[^;]*;\s*(\w+\s*--|--\s*\w+|\w+\s*-=\s*1)\s*\)'
}

$found = [ordered]@{}
foreach ($check in $checks.Keys) { $found[$check] = 0 }
function Test-Line([string]$file, [int]$line, [string]$text) {
    if ($text -match '^\s*(//|/\*|\*)') { return }
    foreach ($check in $checks.Keys) {
        if ($text -cmatch $checks[$check]) {
            $found[$check]++
            "${file}:${line}: ${check}: $($text.Trim())"
        }
    }
}

$mergeBase = git merge-base $Base HEAD
if ($LASTEXITCODE -ne 0) { throw "no merge base between '$Base' and HEAD" }
$diff = git -c core.quotePath=false diff -U0 --no-color --src-prefix=a/ --dst-prefix=b/ $mergeBase -- '*.cs'
if ($LASTEXITCODE -ne 0) { throw "git diff against $mergeBase failed" }
$file = ''
$line = 0
foreach ($row in $diff) {
    $row = $row.TrimEnd("`r")
    if ($row -match '^\+\+\+ b/(.+)$') { $file = $Matches[1]; continue }
    if ($row -match '^@@ -\d+(?:,\d+)? \+(\d+)') { $line = [int]$Matches[1]; continue }
    if ($row.StartsWith('+') -and -not $row.StartsWith('+++')) {
        Test-Line $file $line $row.Substring(1)
        $line++
    }
}
foreach ($new in (git -c core.quotePath=false ls-files --others --exclude-standard -- '*.cs')) {
    $n = 0
    foreach ($text in (Get-Content -LiteralPath $new)) { $n++; Test-Line $new $n $text }
}

''
'summary: ' + (($checks.Keys | ForEach-Object { "$_ $($found[$_])" }) -join ', ')
'For each hit: name the engine function this mirrors (file:line), and say whether the engine holds this state per'
'frame or we derive it from a tick or from the whole demo. A hit in code that deletes the old band is expected.'
exit 0
