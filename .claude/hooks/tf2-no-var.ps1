# Refuses an Edit or Write that puts `var` into a C# file.
#
# THE RULE: no `var`, anywhere - a declaration, `foreach (var ...)`, `out var`, `using var`, a deconstruction, a `var`
# pattern in a switch. The owner, 2026-12-01: "nothing should be a var really, i hate var usage" ... "thats been a rule
# since the get go, but never been a hook, so it might have been forgotten".
#
# WHY A HOOK WHEN THE BUILD ALREADY ERRS. `.editorconfig` sets `csharp_style_var_*` to `false:error` (IDE0008), and a
# sweep that day still found four: a `var` pattern in a switch expression (`KeyNames.cs`, which IDE0008 does not
# report), an anonymous type's `var` and its `foreach` (`NetworkedPropertyCoverageTests.cs`, where IDE0008 cannot ask
# for a type that has no name), and a script outside every project (`tools/differential/DumpFlattened.cs`, which no
# build compiles). The analyzer covers what it can type; this covers the text.
#
# THE MATCH, decidable from the payload alone: the text written (`new_string` or `content`) to a `.cs` file, with
# string literals and `//` comments removed, contains `var` as a keyword followed by an identifier, `(` or `@`. Prose in
# a comment or a one-line string passes; a verbatim or raw multi-line string holding "var x" would be refused.
#
# A `var` PATTERN IS `var` TOO (`is var x`, `{ Speed: var speed }`, `var code =>`): IDE0008 skips them, and the sweep found
# about 85. An edit whose new text keeps one of them is refused until it is named - so touching such a line converts it.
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
$text = if ($null -ne $edit.PSObject.Properties['new_string']) { [string]$edit.new_string }
        elseif ($null -ne $edit.PSObject.Properties['content']) { [string]$edit.content }
        else { '' }

# String literals emptied, then a `//` to the end of its line (`///` docs included) dropped, so prose saying "var" passes.
$code = ($text -split "`r?`n" | ForEach-Object { ($_ -replace '"(?:[^"\\]|\\.)*"', '""') -replace '//.*$', '' }) -join "`n"

$found = [regex]::Match($code, '(?<![\w.@])var\s+[A-Za-z_@(]')
if (-not $found.Success) { exit 0 }

$reason = "Blocked: this writes '" + $found.Value.Trim() + "' into a C# file. No var, anywhere (owner, 2026-12-01): " +
          "name the type - for an anonymous type, a small named record; for a switch's catch-all, the switched type."
@{ hookSpecificOutput = @{
      hookEventName            = 'PreToolUse'
      permissionDecision       = 'deny'
      permissionDecisionReason = $reason } } | ConvertTo-Json -Depth 4 -Compress
exit 0
