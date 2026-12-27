# Refuses `git worktree add` onto C: in this repository.
#
# WHY. On 2026-12-26 C: had 6.5 GB left of 931: 170 of this repository's worktrees sat on it, with 120 GB of bin and obj. The owner: "tell it [to]
# clean itself up and make sure they start cleaning themselves up, especially if they are working on c" (D306). build/clean-worktrees.ps1 clears what
# is finished; this keeps new ones off the full drive.
#
# HOW. A Bash or PowerShell command with `git worktree add`: the first path-like word after it (options and their values left out) must be on another
# drive. A relative path is judged by the folder the command runs in.
#
# THE CORRECT FORM: git worktree add -b fix/x F:/wt-x main
#
# Fails open (exit 0) on unreadable input. Tests: tf2-worktree-off-c.tests.json.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $call = $raw | ConvertFrom-Json
    if ([string]$call.tool_name -notin @('Bash', 'PowerShell')) { exit 0 }

    foreach ($add in [regex]::Matches([string]$call.tool_input.command, '\bworktree\s+add\b(?<rest>[^\n;&|]*)')) {
        $words = [regex]::Matches($add.Groups['rest'].Value, '"[^"]*"|''[^'']*''|\S+') | ForEach-Object { $_.Value.Trim('"', "'") }
        $path = $null
        for ($i = 0; $i -lt $words.Count; $i++) {
            if ($words[$i] -in '-b', '-B', '--reason') { $i++; continue }
            if ($words[$i] -like '-*') { continue }
            $path = $words[$i]
            break
        }
        if (-not $path) { continue }

        $onC = $path -match '^(/c/|c:|~|\$HOME|/tmp)' -or ($path -notmatch '^([a-z]:|/)' -and [string]$call.cwd -match '^(/c/|c:)')
        if ($onC) {
            $reason = "A new worktree goes on F:, not C: (D306; C: was down to 6.5 GB on 2026-12-26). Use: git worktree add <options> F:/wt-<name> <commit>. End it when the work is merged."
            @{ hookSpecificOutput = @{ hookEventName = 'PreToolUse'; permissionDecision = 'deny'; permissionDecisionReason = $reason } } | ConvertTo-Json -Compress
            exit 0
        }
    }
    exit 0
}
catch {
    [Console]::Error.WriteLine("tf2-worktree-off-c: $($_.Exception.Message)")
    exit 0
}
