# Refuses a review brief that does not ask for the structure check; reminds the lead's own review skills.
# Why, and the owner's words: D283 in docs/DECISIONS.md ("Every review checks the structure"). The check must be IN
# the brief each reviewer receives, which is where this hook looks (same reason as require-subagent-terse-mode.ps1).
#
# A REVIEW IS RECOGNISED BY A STRUCTURAL SIGNAL, NEVER BY WORDS. Four review rounds (2026-12-08) tried words: first
# the brief's prose, then its description and title. Each round's fix blocked some fix briefs ("Review fixes b902",
# "Parity audit B690") and missed some reviews ("Fix round 3 review", "Reviewing b902"), because a label is prose too.
# So the signals are fields that mean "review" and nothing else:
#   - delegate_task `role: "review"` (every review seat is launched this way: docs/memory/three-reviews-every-merge.md);
#   - Agent `subagent_type` ending in -reviewer or -auditor (caveman:cavecrew-reviewer, instrument-auditor);
#   - a Write of a credits-queue review prompt directly in `credits-queue/prompts/`, `*review*.md`, not `*review-fix*`;
#   - mcp__gemini__gemini_review, whose `instructions` field must carry the marker (not the diff, which may contain it).
# A review launched any other way is not seen; the memory entry says so. CLI seats (Grok, Mistral Vibe) are unseen too.
# Exempt: an Agent prompt starting "Review target:", the fan-out /code-review writes and no brief of ours can edit.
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
        if ([string]$in.subagent_type -notmatch '(?i)(^|[:-])(reviewer|auditor)$') { exit 0 }
        $text = [string]$in.prompt
        if ($text -match '^\s*Review target:') { exit 0 }
    }
    elseif ($tool -like '*delegate_task') {
        if ([string]$in.role -ne 'review') { exit 0 }
        $text = [string]$in.task
    }
    elseif ($tool -eq 'Write') {
        $name = [string]$in.file_path
        if ($name -notmatch 'credits-queue[\\/]prompts[\\/][^\\/]*review[^\\/]*\.md$') { exit 0 }
        if ((Split-Path $name -Leaf) -match '(?i)review[-_]?fix') { exit 0 }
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
