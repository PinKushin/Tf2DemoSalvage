# Refuses a review brief that does not ask for the structure check; reminds the lead's own review skills.
# Why, and the owner's words: D283 in docs/DECISIONS.md ("Every review checks the structure"). The check must be IN
# the brief each reviewer receives, which is where this hook looks (same reason as require-subagent-terse-mode.ps1).
#
# WHAT COUNTS AS A REVIEW BRIEF (a mention of "review" does not: a fix brief names the findings it fixes):
#   - delegate_task with role "review", or whose task has a line that starts "Review"/"Audit" (after a MODE line);
#   - Agent whose subagent_type or description says review/audit, or whose prompt has such a line;
#   - a Write of a credits-queue review prompt, `<bug>-review-<N>.md` (the path tf2-review-round-five keys on);
#   - mcp__gemini__gemini_review, always.
# Exempt: prompts starting "Review target:", which /code-review's own fan-out writes and no brief of ours can edit;
# the Skill reminder covers that pass.
#
# Skill code-review, caveman-review or ponytail-review: additional context, no deny.
# Fails open (exit 0) on unreadable input. Tests: tf2-review-checks-structure.tests.json.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$Marker = 'STRUCTURE CHECK'
$Paragraph = 'STRUCTURE CHECK (D283): run `pwsh build/structure-check.ps1 -Base <base>` in the worktree and judge every ' +
    'hit. For each state the change adds or alters, name the engine function it mirrors (file:line) and say whether ' +
    'the engine holds it per frame or we derive it from a tick or the whole demo. Check every "all/every/only X goes ' +
    'through Y" claim by counting references (agent-lsp find_references, or the script''s -Census), never from a header.'
$TaskLine = '(?im)^\W*(independent\s+|code\s+)?(review|audit)\b'
$Named = '(?i)\b(review|reviewer|audit)\b'

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $call = $raw | ConvertFrom-Json
    $tool = [string]$call.tool_name
    $in = $call.tool_input

    if ($tool -eq 'Skill') {
        if ([string]$in.skill -notmatch 'review') { exit 0 }
        $note = "Run the structure check in this review too: $Paragraph"
        @{ hookSpecificOutput = @{ hookEventName = 'PreToolUse'; additionalContext = $note } } | ConvertTo-Json -Compress
        exit 0
    }

    $isReview = $false
    $text = ''
    if ($tool -eq 'Agent') {
        $text = [string]$in.prompt
        $isReview = ([string]$in.subagent_type -match $Named) -or ([string]$in.description -match $Named) -or ($text -match $TaskLine)
    }
    elseif ($tool -like '*delegate_task') {
        $text = [string]$in.task
        $isReview = ([string]$in.role -eq 'review') -or ($text -match $TaskLine)
    }
    elseif ($tool -eq 'Write') {
        if ([string]$in.file_path -notmatch '-review-\d+\.md$') { exit 0 }
        $text = [string]$in.content
        $isReview = $true
    }
    elseif ($tool -like 'mcp__gemini__gemini_review') {
        $text = $in | ConvertTo-Json -Depth 5 -Compress
        $isReview = $true
    }
    else { exit 0 }

    if (-not $isReview) { exit 0 }
    if ($text -match '^\s*Review target:') { exit 0 }
    if ($text.Contains($Marker)) { exit 0 }

    $reason = 'Blocked: a review brief must ask for the structure check (owner, 2026-12-08; D283). Paste this into ' +
        "the brief: $Paragraph"
    @{ hookSpecificOutput = @{
          hookEventName = 'PreToolUse'
          permissionDecision = 'deny'
          permissionDecisionReason = $reason } } | ConvertTo-Json -Compress
    exit 0
}
catch {
    [Console]::Error.WriteLine("tf2-review-checks-structure: $($_.Exception.Message)")
    exit 0
}
