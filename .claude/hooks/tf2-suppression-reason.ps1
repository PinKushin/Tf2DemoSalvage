# Refuses an Edit or Write that adds an analyzer suppression with no reason written beside it.
#
# THE RULE (global CLAUDE.md, "Zero Warnings"): `#pragma warning disable` and `[SuppressMessage]` only for a demonstrable
# false positive - "never suppress to hide a real bug". A reason nobody wrote cannot be checked, so the reason is the
# demonstration. D274 (2026-12-01): a sweep found 27 bare pragmas (21 explained only by a comment on the line above) and 43
# `SuppressMessage` attributes without a `Justification`; nothing at the edit asked for one. The owner: "and you can do
# those fixes too".
#
# THE MATCH, from the payload alone: in a `.cs` file, a `#pragma warning disable ...` with no `//` comment on its line nor
# a `//` comment line directly above it; or a `[SuppressMessage(...)]` / `[assembly: SuppressMessage(...)]` with no
# `Justification =` and no `//` comment line directly above. On an Edit, only suppressions the new text adds are judged:
# one also in the old text passes.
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

if ($path -notmatch '\.cs$') { exit 0 }

$edit = $call.tool_input
$isEdit = $null -ne $edit.PSObject.Properties['new_string']
$text = if ($isEdit) { [string]$edit.new_string } elseif ($null -ne $edit.PSObject.Properties['content']) { [string]$edit.content } else { '' }
$old = if ($isEdit) { [string]$edit.old_string } else { '' }

function Get-Unexplained([string]$source) {
    $lines = $source -split "`r?`n"
    $found = [System.Collections.Generic.List[string]]::new()
    for ($at = 0; $at -lt $lines.Count; $at++) {
        $line = $lines[$at]
        $above = if ($at -gt 0) { $lines[$at - 1] } else { '' }
        $commentAbove = $above -match '^\s*//'
        if ($line -match '^\s*#pragma\s+warning\s+disable\b' -and $line -notmatch '//' -and -not $commentAbove) {
            $found.Add($line.Trim())
        }
        elseif ($line -match '\[(assembly:\s*)?SuppressMessage\s*\(' -and $line -notmatch 'Justification\s*=' -and -not $commentAbove) {
            $found.Add($line.Trim())
        }
    }
    return $found
}

$before = [System.Collections.Generic.HashSet[string]]::new([string[]]@(Get-Unexplained $old))
$bad = @(Get-Unexplained $text | Where-Object { -not $before.Contains($_) } | Select-Object -Unique)
if ($bad.Count -eq 0) { exit 0 }

$reason = "Blocked: '" + $bad[0] + "' suppresses an analyzer with no reason beside it. A suppression is only for a " +
          "demonstrable false positive (CLAUDE.md, Zero Warnings; D274): say why on its line (// ...), in the comment line " +
          "directly above, or as SuppressMessage's Justification - or fix the code instead."
@{ hookSpecificOutput = @{
      hookEventName            = 'PreToolUse'
      permissionDecision       = 'deny'
      permissionDecisionReason = $reason } } | ConvertTo-Json -Depth 4 -Compress
exit 0
