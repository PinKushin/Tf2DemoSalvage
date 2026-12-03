# Refuses an Edit or Write that adds a test method not named `{Subject}_{Scenario}_{Expected}`.
#
# THE RULE (CLAUDE.md "Test naming"; D274): every test method is `{Subject}_{Scenario}_{Expected}` - three parts, each
# a word or more, joined by underscores. The owner, 2026-12-01: "we should probably clean up the test naming now too" ...
# "we havent been converting, theve just stayed alive". The convention was written down in 2026-09 with "convert a file's
# names when editing it", and about 800 prose names survived it - a rule in a document, with nothing at the edit.
#
# THE MATCH, from the payload alone: in a `.cs` file under `tests/`, a method declared within six lines after a `[Test]`,
# `[TestCase(...)]` or `[TestCaseSource(...)]` attribute, whose name does not split into three or more non-empty parts on
# `_`. On an Edit only names the new text adds are judged - a name already in the old text passes, so editing near one
# of the ~800 old names is not refused; renaming it is the cleanup, not the edit's business.
#
# PreToolUse on Edit|Write: reads the tool call from stdin.

$ErrorActionPreference = 'Stop'

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $call = $raw | ConvertFrom-Json
    $path = [string]$call.tool_input.file_path
    if ([string]::IsNullOrWhiteSpace($path)) { exit 0 }
} catch { exit 0 }   # Never let the guard break the tool it guards.

if (($path -replace '\\', '/') -notmatch '(^|/)tests/.+\.cs$') { exit 0 }

$edit = $call.tool_input
$isEdit = $null -ne $edit.PSObject.Properties['new_string']
$text = if ($isEdit) { [string]$edit.new_string } elseif ($null -ne $edit.PSObject.Properties['content']) { [string]$edit.content } else { '' }
$old = if ($isEdit) { [string]$edit.old_string } else { '' }

function Get-TestNames([string]$source) {
    $lines = $source -split "`r?`n"
    $names = [System.Collections.Generic.List[string]]::new()
    for ($at = 0; $at -lt $lines.Count; $at++) {
        if ($lines[$at] -notmatch '^\s*\[(Test|TestCase|TestCaseSource)\b') { continue }
        for ($next = $at + 1; $next -lt [Math]::Min($at + 7, $lines.Count); $next++) {
            if ($lines[$next] -match '^\s*(public|internal|private)\s+(static\s+)?(async\s+)?(void|Task)\s+([A-Za-z0-9_]+)\s*[(<]') {
                $names.Add($Matches[5]); break
            }
        }
    }
    return $names
}

$before = [System.Collections.Generic.HashSet[string]]::new([string[]]@(Get-TestNames $old))
$bad = @(Get-TestNames $text | Where-Object {
    -not $before.Contains($_) -and @($_ -split '_' | Where-Object { $_ -ne '' }).Count -lt 3
} | Select-Object -Unique)
if ($bad.Count -eq 0) { exit 0 }

$reason = "Blocked: test method '" + ($bad -join "', '") + "' is not named {Subject}_{Scenario}_{Expected} (CLAUDE.md, " +
          "D274). Read what it asserts: the subject is the method or operation under test, the scenario the condition, " +
          "the expected the predicted observation - e.g. Decode_SoundAfterAStopWithoutFlags_InheritsSndStop."
@{ hookSpecificOutput = @{
      hookEventName            = 'PreToolUse'
      permissionDecision       = 'deny'
      permissionDecisionReason = $reason } } | ConvertTo-Json -Depth 4 -Compress
exit 0
