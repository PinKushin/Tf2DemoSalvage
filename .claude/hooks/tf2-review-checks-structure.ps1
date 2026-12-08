# Refuses a review brief that does not ask for the structure check; reminds the lead's own review skills.
# Why, and the owner's words: D283 in docs/DECISIONS.md ("Every review checks the structure"). The check must be IN
# the brief each reviewer receives, which is where this hook looks (same reason as require-subagent-terse-mode.ps1).
#
# A REVIEW IS RECOGNISED BY AN EXPLICIT SIGNAL, NEVER BY THE BRIEF'S PROSE. Two review rounds (2026-12-08) showed that
# matching "review" in free text both blocks fix briefs ("Review findings 1-4: apply them") and misses real reviews
# ("Please review…", "You are reviewer 2"). So launch every review with one of:
#   - delegate_task `role: "review"`, or no role and a `title` naming a review;
#   - Agent `subagent_type` ending in -reviewer/-auditor, or a `description` naming a review;
#   - "naming a review": the word review/re-review/audit anywhere, except "review findings/notes/comments/results/docs",
#     "audit trail", and a description or title that starts Fix/Apply/Implement/Address (fix briefs);
#   - a Write of a credits-queue review prompt, `credits-queue/.../*review*.md` (the job .json holds only a path);
#   - mcp__gemini__gemini_review, whose `instructions` field must carry the marker (not the diff, which may contain it).
# Exempt: an Agent prompt starting "Review target:", the fan-out /code-review writes and no brief of ours can edit;
# the Skill reminder covers that pass.
#
# Skill code-review, caveman:caveman-review or ponytail:ponytail-review: additional context, no deny.
# Fails open (exit 0) on unreadable input. Tests: tf2-review-checks-structure.tests.json.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$Marker = 'STRUCTURE CHECK'
$Paragraph = 'STRUCTURE CHECK (D283): run `pwsh build/structure-check.ps1 -Base <base>` in the worktree and judge every ' +
    'hit. For each state the change adds or alters, name the engine function it mirrors (file:line) and say whether ' +
    'the engine holds it per frame or we derive it from a tick or the whole demo. Check every "all/every/only X goes ' +
    'through Y" claim by counting references (agent-lsp find_references, or the script''s -Census), never from a header.'
$ReviewerType = '(?i)(^|[:-])(reviewer|auditor)$'
$NamesReview = '(?i)\b(re-?)?(review|audit)\b(?!\s+(findings?|notes?|comments?|results?|docs?|trail)\b)'
$FixBrief = '(?i)^\W*(fix|apply|implement|address)\b'
function Test-NamesReview([string]$s) { ($s -match $NamesReview) -and ($s -notmatch $FixBrief) }

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $call = $raw | ConvertFrom-Json
    $tool = [string]$call.tool_name
    $in = $call.tool_input

    if ($tool -eq 'Skill') {
        if ([string]$in.skill -notmatch '^(code-review|caveman:caveman-review|ponytail:ponytail-review)$') { exit 0 }
        $note = "Run the structure check in this review too: $Paragraph"
        @{ hookSpecificOutput = @{ hookEventName = 'PreToolUse'; additionalContext = $note } } | ConvertTo-Json -Compress
        exit 0
    }

    $text = ''
    if ($tool -eq 'Agent') {
        $text = [string]$in.prompt
        if ($text -match '^\s*Review target:') { exit 0 }
        if (-not (([string]$in.subagent_type -match $ReviewerType) -or (Test-NamesReview ([string]$in.description)))) { exit 0 }
    }
    elseif ($tool -like '*delegate_task') {
        $role = [string]$in.role
        $isReview = ($role -eq 'review') -or ((-not $role) -and (Test-NamesReview ([string]$in.title)))
        if (-not $isReview) { exit 0 }
        $text = [string]$in.task
    }
    elseif ($tool -eq 'Write') {
        if ([string]$in.file_path -notmatch 'credits-queue[\\/].*\breview\b[^\\/]*\.md$') { exit 0 }
        $text = [string]$in.content
    }
    elseif ($tool -eq 'mcp__gemini__gemini_review') {
        $text = [string]$in.instructions
    }
    else { exit 0 }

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
